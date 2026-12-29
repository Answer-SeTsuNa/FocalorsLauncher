"""Compile the pinned Lite release in isolation. Never copy an entire build tree."""
import os
from pathlib import Path
import shutil
import struct
import subprocess
from tempfile import TemporaryDirectory

from official_plugins import LITE_DEFAULTS, LITE_NAME, LITE_PLUGIN


def find_msbuild():
    vswhere = Path(os.environ['ProgramFiles(x86)']) / 'Microsoft Visual Studio/Installer/vswhere.exe'
    if vswhere.is_file():
        root = subprocess.check_output([
            str(vswhere), '-latest', '-products', '*', '-requires',
            'Microsoft.VisualStudio.Component.VC.Tools.x86.x64', '-property', 'installationPath', '-utf8'
        ], encoding='utf-8-sig').strip()
        if root:
            return Path(root) / 'MSBuild/Current/Bin/MSBuild.exe'
    raise RuntimeError('Lite release requires Visual Studio with the x64 C++ build tools.')


def verify_lite_dll(path):
    data = path.read_bytes()
    error = f'Expected a compiled x64 Lite DLL: {path.name}'
    if len(data) < 64 or data[:2] != b'MZ':
        raise RuntimeError(error)
    offset = struct.unpack_from('<I', data, 60)[0]
    if offset + 26 > len(data) or data[offset:offset+4] != b'PE\0\0':
        raise RuntimeError(error)
    machine, flags, magic = struct.unpack_from('<H16xHH', data, offset + 4)
    if machine != 0x8664 or not (flags & 0x2000) or magic != 0x20b:
        raise RuntimeError(error)


def stage_lite(repo, payload):
    # prepare.py checks the locked HEAD and clean index first. Export tracked
    # files only so stale outputs and untracked settings never enter the build.
    with TemporaryDirectory(prefix='focalors-lite-') as temp:
        root = Path(temp)
        subprocess.run(['git', '--no-replace-objects', '-C', str(repo), 'checkout-index', '--all',
                        f'--prefix={root.as_posix()}/'], check=True)
        subprocess.run([str(find_msbuild()), f'{LITE_NAME}.vcxproj', '-nologo', '-v:minimal',
                        '-p:Configuration=Release', '-p:Platform=x64',
                        '-p:OutDir=out\\'], cwd=root, check=True)
        dll = root / 'out' / Path(LITE_PLUGIN).name
        verify_lite_dll(dll)
        target = payload / LITE_PLUGIN
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(dll, target)
        for destination, source in LITE_DEFAULTS.items():
            shutil.copyfile(root / source, payload / destination)
