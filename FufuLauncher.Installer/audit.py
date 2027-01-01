from pathlib import Path
import hashlib
import json
import re
import zipfile
import argparse
from official_plugins import (LITE_DEFAULTS, LITE_NAME, LITE_PLUGIN, PLUGIN_FILES, RETIRED_FILES,
                              SIGNATURES, installer_entries, replacement_targets, verify_official_signatures)
from lite_release import verify_lite_dll
from feature_audit import verify as verify_local_imports
from plugin_inputs import check_inputs, check_payload

parser = argparse.ArgumentParser()
parser.add_argument('--with-plugins', action='store_true')
parser.add_argument('--plugin-inputs', type=Path)
args = parser.parse_args()
if args.plugin_inputs and not args.with_plugins:
    parser.error('--plugin-inputs requires --with-plugins')
if not __debug__:
    raise RuntimeError('Run the audit without Python optimization.')


out = Path(__file__).resolve().parents[1]
payload = out / 'artifacts/installer/Payload'
manifest = json.loads((out / 'FufuLauncher.Installer/payload-manifest.json').read_text(encoding='utf-8'))
expected_paths = {item['path'] for item in manifest}
actual_paths = {file.relative_to(payload).as_posix() for file in payload.rglob('*') if file.is_file()}
assert actual_paths == expected_paths, 'Unlisted/missing payload files'
assert not any(path.lower().startswith(('assets/trust/', 'trust/')) for path in actual_paths), 'Obsolete trust data'
assert {path for path in actual_paths if path.lower().endswith('.sig')} == (SIGNATURES if args.with_plugins else set())
installer_list = (payload.parent / 'payload-files.iss').read_text(encoding='utf-8-sig').splitlines()
assert installer_list == [line for record in manifest for line in installer_entries(record['path'])], 'Installer file list mismatch'
target_list = (payload.parent / 'replace-targets.txt').read_text(encoding='utf-8-sig').splitlines()
assert target_list == list(replacement_targets(manifest)), 'Upgrade check file list mismatch'
forbidden_suffixes = {'.db', '.sqlite', '.sqlite3', '.log', '.pdb', '.pfx', '.key', '.dpapi', '.user'}
forbidden_suffixes.update({'.cer', '.pem', '.p12', '.der', '.crt'})
forbidden_suffixes.update({'.c', '.cc', '.cpp', '.cxx', '.h', '.hh', '.hpp', '.hxx', '.inl', '.asm',
                           '.rc', '.sln', '.slnx', '.vcxproj', '.filters', '.cs', '.csproj', '.lib',
                           '.7z', '.rar', '.tar', '.gz', '.tgz', '.bz2', '.xz', '.zst', '.nupkg'})
forbidden_names = {'cookies', 'cookies.json', 'uids.json', 'game_accounts.json', 'gacha_data.json',
                   'paths.json', 'trust-policy.json', 'localsettings.db', 'migration.txt', 'preview.ready'}
forbidden_parts = {'data', 'cache', 'logs', 'settings', 'webview2', '.git', '.vs', 'obj', 'bin'}
credential_patterns = [
    re.compile(rb'(?:ltuid(?:_v2)?|account_id|login_uid)\s*[=:]\s*[\"\x27]?\d{5,}', re.I),
    re.compile(rb'(?:stoken|ltoken|cookie_token|login_ticket|authkey)\s*[=:]\s*[\"\x27]?[A-Za-z0-9_%+/=-]{20,}', re.I),
]
findings = []
for item in manifest:
    rel = Path(item['path'])
    assert rel.suffix.lower() not in forbidden_suffixes, rel
    assert rel.name.lower() not in forbidden_names, rel
    assert not any(part.lower() in forbidden_parts or '.exe.webview2' in part.lower() for part in rel.parts[:-1]), rel
    data = (payload / rel).read_bytes()
    # Only the single-entry UI recovery archive verified below may ship.
    if item['path'] != 'LocalFiles/WinUI.zip':
        assert rel.suffix.lower() != '.zip', f'Unexpected archive: {rel}'
        # Compression libraries can contain an empty ZIP footer as a literal.
        if zipfile.is_zipfile(payload / rel):
            with zipfile.ZipFile(payload / rel) as archive:
                assert not archive.infolist(), f'Unexpected archive: {rel}'
    assert hashlib.sha256(data).hexdigest() == item['sha256'], rel
    assert str(Path.home()).encode('utf-8') not in data and str(Path.home()).encode('utf-16le') not in data, rel
    if rel.suffix.lower() in {'.json', '.ini', '.cfg', '.txt', '.md', '.html', '.js'}:
        if any(pattern.search(data) for pattern in credential_patterns):
            findings.append(item['path'])
assert not findings, f'Credential-like values require review in: {findings}'
required = {'FufuLauncher.exe', 'FufuLauncher.dll', 'FufuLauncher.pri', 'App.xbf',
            'MainWindow.xbf', 'Views/Pages/PluginPage.xbf', 'Views/Pages/PluginSettingsPage.xbf',
            'Plugins/FuFuPlugin/config.ini', 'CaptureApp.exe'}
required.add('LocalFiles/WinUI.zip')
assert required <= actual_paths, required - actual_paths
verify_local_imports(payload)
assert not RETIRED_FILES.intersection(
    path.lower() for path in actual_paths), 'Retired application files in payload'
with zipfile.ZipFile(payload / 'LocalFiles/WinUI.zip') as archive:
    version = json.loads((payload / 'LocalFiles/Update.json').read_text(encoding='utf-8-sig'))['Version']
    pri = (payload / 'FufuLauncher.pri').read_bytes()
    entry = f"{version}/{hashlib.sha256(pri).hexdigest().upper()}.pri"
    assert archive.namelist() == [entry] and archive.read(entry) == pri, 'WinUI backup mismatch'
allowed_plugin_files = {'Plugins/FuFuPlugin/config.ini'}
if args.with_plugins:
    assert PLUGIN_FILES <= actual_paths, PLUGIN_FILES - actual_paths
    allowed_plugin_files.update(p for p in PLUGIN_FILES if p.startswith('Plugins/'))
    verify_official_signatures(payload=True)
    verify_lite_dll(payload / LITE_PLUGIN)
    if args.plugin_inputs:
        pins = json.loads((out / 'repositories.lock.json').read_text(encoding='utf-8'))
        check_payload(payload, check_inputs(args.plugin_inputs, pins))
    else:
        for destination, source in LITE_DEFAULTS.items():
            assert (payload / destination).read_bytes() == (out.parent / LITE_NAME / source).read_bytes(), destination
else:
    assert not PLUGIN_FILES.intersection(actual_paths)
actual_plugin_files = {p for p in actual_paths if p.lower().startswith('plugins/')}
assert actual_plugin_files == allowed_plugin_files, actual_plugin_files ^ allowed_plugin_files

report = {
    'payload_files': len(manifest),
    'payload_bytes': sum(item['size'] for item in manifest),
    'source': 'desktop publish and source-controlled defaults',
    'include_plugins': args.with_plugins,
    'plugin_source_included': False,
    'lite_plugin_included': LITE_PLUGIN in actual_paths,
    'verified_plugin_signatures': len(SIGNATURES) if args.with_plugins else 0,
    'private_data_files': 0,
    'credential_pattern_findings': findings,
    'embedded_private_build_paths': 0,
    'acceptance_record_files': 0,
    'personal_profile_directories_included': False,
    'result': 'passed',
}
(out / 'FufuLauncher.Installer/privacy-audit.json').write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
print(json.dumps(report, ensure_ascii=False))
