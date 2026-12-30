"""Publish the two plugin runtimes without importing settings or granting trust."""
import argparse
import json
import os
import shutil
import stat
import sys
from pathlib import Path
from tempfile import NamedTemporaryFile, TemporaryDirectory

from official_plugins import (LITE_PLUGIN, MAIN_PLUGIN, MODULES, PLUGIN_FILES, SIGNATURES,
                              preserve_config, verify_official_signatures)
from plugin_inputs import EXTRA, INDEX, check_inputs, check_repository, digest, stage_from_sources

ROOT = Path(__file__).resolve().parents[1]
MAIN_INI = 'Plugins/FuFuPlugin/config.ini'


def plain(path):
    """Reject linked destinations, including junctions and dangling links."""
    for part in (path, *path.parents):
        try:
            info = part.lstat()
        except FileNotFoundError:
            continue
        if stat.S_ISLNK(info.st_mode) or getattr(info, 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT:
            raise ValueError(f'Unexpected link in preview path: {part.name}')
    return path


def existing(root, name):
    dll = root / name
    variants = (dll, Path(str(dll) + '.disabled'), dll.with_suffix('.disabled'))
    found = [path for path in variants if plain(path).exists()]
    if len(found) > 1:
        raise ValueError(f'Conflicting enabled and disabled copies: {name}')
    return found[0] if found else None


def destinations(root):
    # Same defaults as UpgradeGuard.iss. Preserve either legacy disabled spelling.
    main = existing(root, MAIN_PLUGIN)
    lite = existing(root, LITE_PLUGIN)
    if main == root / MAIN_PLUGIN and lite == root / LITE_PLUGIN:
        raise ValueError('Both plugin modes are active. Select one mode before publishing.')
    paths = {name: root / name for name in PLUGIN_FILES | {MAIN_INI}}
    paths[MAIN_PLUGIN] = main or (root / (MAIN_PLUGIN + '.disabled') if lite == root / LITE_PLUGIN
                                  else root / MAIN_PLUGIN)
    paths[LITE_PLUGIN] = lite or root / (LITE_PLUGIN + '.disabled')
    for path in paths.values():
        if plain(path).exists() and not path.is_file():
            raise ValueError(f'Expected a file: {path.name}')
    return paths


def inputs(root, temp, preflight):
    pins = json.loads((root / 'repositories.lock.json').read_text(encoding='utf-8'))
    distribution = root.parent / 'FocalorsLauncher-Plugins/LocalV1.1'
    signatures = root / 'artifacts/plugin-signing'
    files = {name: distribution / name for name in MODULES}
    files.update({name: signatures / name for name in SIGNATURES})
    files[MAIN_INI] = root / 'FufuLauncher' / MAIN_INI
    verify_official_signatures()
    local = plain(root / '.preview-plugins')
    if local.exists():
        # Reuse the exact approved build, so a launcher-only edit does not change
        # the Lite fingerprint or invalidate the user's existing trust choice.
        directory = plain(local / 'inputs')
        expected = plain(local / 'inputs.sha256').read_text(encoding='ascii').strip().lower()
        if digest(plain(directory / INDEX)) != expected:
            raise ValueError('Preview manifest does not match its approved SHA-256.')
        checksums = check_inputs(directory, pins)
        for name in SIGNATURES:
            if digest(files[name]) != checksums[name]:
                raise ValueError(f'Unexpected preview signature: {name}')
    elif preflight:
        for repo in ('YuanShen-UnlockerLite', 'FocalorsLauncher.UnlockerIsland'):
            check_repository(root.parent / repo, pins)
        return
    else:
        directory = temp
        stage_from_sources(root, directory, pins)
    files.update({name: directory / name for name in EXTRA})
    for name, path in files.items():
        if not plain(path).is_file() or not path.stat().st_size:
            raise ValueError(f'Missing preview file: {name}')
    return files


def replace(source, target, checksum):
    target.parent.mkdir(parents=True, exist_ok=True)
    with NamedTemporaryFile(dir=target.parent, delete=False) as handle:
        temp = Path(handle.name)
    try:
        shutil.copyfile(source, temp)
        if digest(temp) != checksum:
            raise ValueError(f'Copy changed: {target.name}')
        os.replace(temp, target)
    finally:
        temp.unlink(missing_ok=True)


def sync(root, files, targets):
    if not plain(root / 'FufuLauncher.exe').is_file():
        raise ValueError('An existing desktop build is required.')
    if files.keys() != targets.keys():
        raise ValueError('Incomplete preview plugin file list.')
    expected = {name: digest(source) for name, source in files.items()}
    changed = {}
    for name, target in targets.items():
        if target.exists():
            previous = digest(target)
            if preserve_config(Path(name)):
                expected[name] = previous
            if previous == expected[name]:
                continue
        changed[name] = target
    # Roll back only the explicitly managed files if a module is in use.
    with TemporaryDirectory(prefix='focalors-backup-') as folder:
        applied = []
        try:
            for name, target in changed.items():
                backup = None
                if target.exists():
                    backup = Path(folder) / name
                    backup.parent.mkdir(parents=True, exist_ok=True)
                    shutil.copyfile(target, backup)
                replace(files[name], target, expected[name])
                applied.append((target, backup))
            if destinations(root) != targets:
                raise ValueError('Plugin mode changed while publishing.')
            for name, target in targets.items():
                if digest(target) != expected[name]:
                    raise ValueError(f'Preview verification failed: {name}')
        except Exception:
            for target, backup in reversed(applied):
                if backup is None:
                    target.unlink(missing_ok=True)
                else:
                    replace(backup, target, digest(backup))
            raise
    return len(changed)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('desktop', type=Path)
    parser.add_argument('--preflight', action='store_true')
    args = parser.parse_args()
    root = args.desktop.absolute()
    targets = destinations(root)
    with TemporaryDirectory(prefix='focalors-plugins-') as folder:
        files = inputs(ROOT, Path(folder), args.preflight)
        if not args.preflight:
            count = sync(root, files, targets)
            print(f'Preview verified: {targets[MAIN_PLUGIN].name}, {targets[LITE_PLUGIN].name}, '
                  f'{len(targets)} runtime files checked, {count} updated.')


if __name__ == '__main__':
    try:
        main()
    except Exception as error:
        sys.exit(f'Preview plugins: {error}')
