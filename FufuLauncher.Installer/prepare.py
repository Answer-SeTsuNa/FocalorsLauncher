from pathlib import Path
import hashlib
import json
import shutil
import subprocess
import argparse
from official_plugins import MODULES, PLUGIN_FILES, RETIRED_FILES, SIGNATURES, installer_entries, replacement_targets, verify_official_signatures

parser = argparse.ArgumentParser()
parser.add_argument('--with-plugins', action='store_true')
parser.add_argument('--release', type=Path)
args = parser.parse_args()
extras = {name.lower() for name in PLUGIN_FILES} | {'nativepluginsource.zip'}


out = Path(__file__).resolve().parents[1]
work = out / 'artifacts/installer'
payload = work / 'Payload'
release = (args.release or out / 'artifacts/desktop').resolve()
if release.is_relative_to(payload.resolve()) or payload.resolve().is_relative_to(release):
    raise RuntimeError('Desktop publish and installer payload must be separate directories')
if not (release / 'FufuLauncher.exe').is_file():
    raise RuntimeError('Clean publish directory is required')
if args.with_plugins:
    verify_official_signatures()
if payload.exists():
    if payload.resolve() != (work.resolve() / 'Payload'):
        raise RuntimeError('Unexpected payload path')
    shutil.rmtree(payload)
payload.mkdir(parents=True)
records = []
for source in sorted(release.rglob('*')):
    if not source.is_file():
        continue
    rel = source.relative_to(release)
    # An incremental publish may still contain the retired store views.
    if rel.as_posix().lower() in RETIRED_FILES or rel.as_posix().lower().startswith(('assets/trust/', 'trust/')):
        continue
    # Never pick up optional files from a previous build or local plugins.
    if rel.parts[0].lower() == 'plugins' or rel.as_posix().lower() in extras:
        continue
    if not source.resolve().is_relative_to(release.resolve()):
        raise RuntimeError(f'Unexpected path outside release: {rel}')
    if source.suffix.lower() in {'.log', '.db', '.sqlite', '.pfx', '.key', '.dpapi', '.pdb'} or source.name.lower() == 'uids.json':
        continue
    if '.exe.WebView2' in str(rel) or any(part.lower() in {'data', 'cache', 'logs', 'settings'} for part in rel.parts[:-1]):
        continue
    before = hashlib.sha256(source.read_bytes()).hexdigest()
    target = payload / rel
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, target)
    if hashlib.sha256(target.read_bytes()).hexdigest() != before:
        raise RuntimeError(f'Copy changed: {rel}')
    if hashlib.sha256(source.read_bytes()).hexdigest() != before:
        raise RuntimeError(f'Release changed while snapshotting: {rel}')
    records.append({'path': rel.as_posix(), 'sha256': before, 'size': target.stat().st_size})

# Use the source defaults for distributable plugin settings; no account data is copied.
default_config = out / 'FufuLauncher/Plugins/FuFuPlugin/config.ini'
(payload / 'Plugins/FuFuPlugin').mkdir(parents=True, exist_ok=True)
shutil.copy2(default_config, payload / 'Plugins/FuFuPlugin/config.ini')
local_version = json.loads((release / 'LocalFiles/Update.json').read_text(encoding='utf-8-sig'))['Version']
release_notes = out / 'ReleaseNotes.md'
if not release_notes.is_file():
    raise RuntimeError('Missing ReleaseNotes.md in the main repository')
shutil.copy2(release_notes, payload / f'README-V{local_version}.md')
if args.with_plugins:
    native = out.parent / 'FocalorsLauncher.UnlockerIsland'
    distribution = out.parent / 'FocalorsLauncher-Plugins'
    lock = json.loads((out / 'repositories.lock.json').read_text(encoding='utf-8'))
    for repo in (native, distribution):
        if not (repo / '.git').exists():
            raise RuntimeError(f'Missing release repository: {repo.name}')
        git = ['git', '-C', str(repo)]
        version = subprocess.check_output(git + ['rev-parse', 'HEAD']).decode().strip()
        if version != lock[repo.name] or subprocess.check_output(git + ['status', '--porcelain', '--untracked-files=no']):
            raise RuntimeError(f'Release repository does not match repositories.lock.json: {repo.name}')
    for name in MODULES:
        shutil.copy2(distribution / 'LocalV1.1' / name, payload / name)
    for name in SIGNATURES:
        shutil.copy2(out / 'artifacts/plugin-signing' / name, payload / name)
    # Only the license is copied from the native source repository.
    shutil.copy2(native / 'LICENSE', payload / 'LICENSE-NativePlugin.txt')

entries = []
manifest = []
for file in sorted(payload.rglob('*')):
    if not file.is_file():
        continue
    rel = file.relative_to(payload)
    entries.extend(installer_entries(rel))
    manifest.append({'path': rel.as_posix(), 'sha256': hashlib.sha256(file.read_bytes()).hexdigest(), 'size': file.stat().st_size})

# Only probe files actually replaced by this installer. Never walk the user's directory.
(work / 'replace-targets.txt').write_text('\n'.join(replacement_targets(manifest)) + '\n', encoding='utf-8-sig')
(work / 'payload-files.iss').write_text('\n'.join(entries) + '\n', encoding='utf-8-sig')
(work / 'source-snapshot.json').write_text(json.dumps(records, ensure_ascii=False, indent=2), encoding='utf-8')
(out / 'FufuLauncher.Installer/payload-manifest.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding='utf-8')
print(f'Snapshotted {len(records)} release files; installer payload {len(manifest)} files')
