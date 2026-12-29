"""Transfer only release inputs to an isolated builder, never the signing key or plugin sources."""
import hashlib
import json
import shutil
import subprocess
from pathlib import Path

from lite_release import stage_lite, verify_lite_dll
from official_plugins import LITE_DEFAULTS, LITE_NAME, LITE_PLUGIN, SIGNATURES, verify_official_signatures

EXTRA = {LITE_PLUGIN, *LITE_DEFAULTS, 'LICENSE-NativePlugin.txt'}
FILES = EXTRA | SIGNATURES
INDEX = 'inputs.json'


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def check_repository(repo, pins):
    git = ['git', '--no-replace-objects', '-C', str(repo)]
    if not (repo / '.git').exists():
        raise RuntimeError(f'Missing release repository: {repo.name}')
    version = subprocess.check_output(git + ['rev-parse', 'HEAD']).decode().strip()
    if version != pins[repo.name] or subprocess.check_output(git + ['status', '--porcelain', '--untracked-files=no']):
        raise RuntimeError(f'Unexpected release revision or changes: {repo.name}')


def stage_from_sources(out, target, pins):
    native = out.parent / 'FocalorsLauncher.UnlockerIsland'
    lite = out.parent / LITE_NAME
    for repo in (lite, native):
        check_repository(repo, pins)
    stage_lite(lite, target)
    shutil.copyfile(native / 'LICENSE', target / 'LICENSE-NativePlugin.txt')


def export(out, target):
    pins = json.loads((out / 'repositories.lock.json').read_text(encoding='utf-8'))
    verify_official_signatures()
    target.mkdir(parents=True, exist_ok=False)
    stage_from_sources(out, target, pins)
    for name in SIGNATURES:
        (target / name).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(out / 'artifacts/plugin-signing' / name, target / name)
    manifest = {'repositories': pins, 'files': {n: digest(target / n) for n in sorted(FILES)}}
    (target / INDEX).write_text(json.dumps(manifest, indent=2) + '\n', encoding='utf-8')
    check_inputs(target, pins)


def check_inputs(directory, pins):
    manifest = json.loads((directory / INDEX).read_text(encoding='utf-8'))
    if manifest.get('repositories') != pins or set(manifest['files']) != FILES:
        raise RuntimeError('Release inputs do not match the pinned repositories or file list.')
    paths = set()
    for path in directory.rglob('*'):
        if path.is_symlink() or not path.resolve().is_relative_to(directory.resolve()):
            raise RuntimeError('Unexpected link in release inputs.')
        if path.is_file():
            paths.add(path.relative_to(directory).as_posix())
    if paths != FILES | {INDEX}:
        raise RuntimeError('Release inputs contain additional or missing files.')
    for name in FILES:
        if digest(directory / name) != manifest['files'][name]:
            raise RuntimeError(f'Release input changed: {name}')
    verify_lite_dll(directory / LITE_PLUGIN)
    return manifest['files']


def copy_inputs(directory, pins, target):
    checksums = check_inputs(directory, pins)
    for name in EXTRA:
        (target / name).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(directory / name, target / name)
    check_payload(target, checksums)


def check_payload(payload, checksums):
    for name in FILES:
        if digest(payload / name) != checksums[name]:
            raise RuntimeError(f'Staged plugin input mismatch: {name}')


if __name__ == '__main__':
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument('destination', type=Path)
    export(Path(__file__).resolve().parents[1], parser.parse_args().destination)
