"""Release-only plugin inputs. Never import binaries or trust decisions from a desktop install."""
from pathlib import Path
import subprocess

MAIN_PLUGIN = 'Plugins/FuFuPlugin/FufuLauncher.UnlockerIsland.dll'
MODULES = ('Launcher.dll', 'Launcher_2.exe', MAIN_PLUGIN)
SIGNATURES = {name + '.sig' for name in MODULES}
PLUGIN_FILES = {*MODULES, *SIGNATURES, 'LICENSE-NativePlugin.txt'}
RETIRED_FILES = {
    'views/pages/pluginstorepage.xbf',
    'views/windows/plugininstallwindow.xbf',
    'views/windows/communitywindow.xbf',
    'views/windows/pluginmirrordownloadwindow.xbf',
    'views/windows/serviceoverviewwebwindow.xbf',
    'moonsharp.interpreter.dll',
    'controls/serviceresponsetimegraph.xbf',
    'controls/serviceuptimegraph.xbf',
    'views/windows/servicemonitordetailwindow.xbf',
    'views/windows/servicestatuswindow.xbf',
    'views/windows/updatenotificationwindow.xbf',
    'views/windows/deviceinfowindow.xbf',
}


def verify_official_signatures(*, payload=False):
    script = Path(__file__).resolve().parents[1] / 'SignOfficialPlugins.ps1'
    subprocess.run(['pwsh', '-NoProfile', '-NonInteractive', '-File', str(script),
                    '-VerifyPayload' if payload else '-Verify'], check=True)


def preserve_config(rel):
    return rel.parts[0] == 'Plugins' and rel.suffix.lower() == '.ini'


def replacement_targets(manifest):
    for item in manifest:
        rel = Path(item['path'])
        if not preserve_config(rel):
            yield str(rel)


def installer_entries(relative_path):
    """Preserve a disabled main plugin on upgrade; its detached signature keeps the canonical name."""
    rel = Path(relative_path)
    directory = '{app}' if str(rel.parent) == '.' else '{app}\\' + str(rel.parent)
    flags = ('onlyifdoesntexist uninsneveruninstall'
             if preserve_config(rel) else 'ignoreversion')
    entry = f'Source: "{{#PayloadDir}}\\{rel}"; DestDir: "{directory}"; Flags: {flags}'
    if rel.as_posix() == MAIN_PLUGIN:
        yield entry + '; Check: not KeepMainPluginDisabled'
        yield entry + f'; DestName: "{rel.name}.disabled"; Check: KeepMainPluginDisabled'
    else:
        yield entry
