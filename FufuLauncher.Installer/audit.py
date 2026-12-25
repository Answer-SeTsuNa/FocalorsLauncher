from pathlib import Path
import hashlib
import json
import re
import zipfile
import argparse

parser = argparse.ArgumentParser()
parser.add_argument('--with-plugins', action='store_true')
args = parser.parse_args()
modules = ('Launcher.dll', 'Launcher_2.exe', 'Plugins/FuFuPlugin/FufuLauncher.UnlockerIsland.dll')
extras = {*modules, 'NativePluginSource.zip', 'LICENSE-NativePlugin.txt'}
if not __debug__:
    raise RuntimeError('Run the audit without Python optimization.')


out = Path(__file__).resolve().parents[1]
payload = out / 'artifacts/installer/Payload'
manifest = json.loads((out / 'FufuLauncher.Installer/payload-manifest.json').read_text(encoding='utf-8'))
expected_paths = {item['path'] for item in manifest}
actual_paths = {file.relative_to(payload).as_posix() for file in payload.rglob('*') if file.is_file()}
assert actual_paths == expected_paths, 'Unlisted/missing payload files'
forbidden_suffixes = {'.db', '.sqlite', '.sqlite3', '.log', '.pdb', '.pfx', '.key', '.dpapi', '.user'}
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
    assert hashlib.sha256(data).hexdigest() == item['sha256'], rel
    assert str(Path.home()).encode('utf-8') not in data and str(Path.home()).encode('utf-16le') not in data, rel
    if rel.suffix.lower() in {'.json', '.ini', '.cfg', '.txt', '.md', '.html', '.js'}:
        if any(pattern.search(data) for pattern in credential_patterns):
            findings.append(item['path'])
assert not findings, f'Credential-like values require review in: {findings}'
required = {'FufuLauncher.exe', 'FufuLauncher.dll', 'FufuLauncher.pri', 'App.xbf',
            'MainWindow.xbf', 'Plugins/FuFuPlugin/config.ini', 'CaptureApp.exe'}
required.add('LocalFiles/WinUI.zip')
assert required <= actual_paths, required - actual_paths
with zipfile.ZipFile(payload / 'LocalFiles/WinUI.zip') as archive:
    version = json.loads((payload / 'LocalFiles/Update.json').read_text(encoding='utf-8-sig'))['Version']
    pri = (payload / 'FufuLauncher.pri').read_bytes()
    entry = f"{version}/{hashlib.sha256(pri).hexdigest().upper()}.pri"
    assert archive.namelist() == [entry] and archive.read(entry) == pri, 'WinUI backup mismatch'
if args.with_plugins:
    assert extras <= actual_paths, extras - actual_paths
    with zipfile.ZipFile(payload / 'NativePluginSource.zip') as source:
        assert source.testzip() is None
        for name in source.namelist():
            rel = Path(name)
            assert not any(part.lower() in forbidden_parts | {'x64', 'win32', 'debug', 'release'} for part in rel.parts[:-1]), name
            assert rel.suffix.lower() not in forbidden_suffixes, name
            data = source.read(name)
            assert str(Path.home()).encode('utf-8') not in data, name
else:
    assert not extras.intersection(actual_paths)
    assert not any(p.lower().startswith('plugins/') and p != 'Plugins/FuFuPlugin/config.ini'
                   for p in actual_paths)

report = {
    'payload_files': len(manifest),
    'payload_bytes': sum(item['size'] for item in manifest),
    'source': 'desktop publish and source-controlled defaults',
    'include_plugins': args.with_plugins,
    'private_data_files': 0,
    'credential_pattern_findings': findings,
    'embedded_private_build_paths': 0,
    'acceptance_record_files': 0,
    'personal_profile_directories_included': False,
    'result': 'passed',
}
(out / 'FufuLauncher.Installer/privacy-audit.json').write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding='utf-8')
print(json.dumps(report, ensure_ascii=False))
