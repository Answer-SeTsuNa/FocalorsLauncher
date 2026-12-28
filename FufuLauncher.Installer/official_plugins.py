"""Release-only plugin inputs. Never import binaries or trust decisions from a desktop install."""
from pathlib import Path
import subprocess

MAIN_PLUGIN = 'Plugins/FuFuPlugin/FufuLauncher.UnlockerIsland.dll'
MODULES = ('Launcher.dll', 'Launcher_2.exe', MAIN_PLUGIN)
SIGNATURES = {name + '.sig' for name in MODULES}
PLUGIN_FILES = {*MODULES, *SIGNATURES, 'LICENSE-NativePlugin.txt'}
RETIRED_VIEWS = {
    'views/pages/pluginstorepage.xbf',
    'views/windows/plugininstallwindow.xbf',
    'views/windows/deviceinfowindow.xbf',
}


def verify_official_signatures(*, payload=False):
    script = Path(__file__).resolve().parents[1] / 'SignOfficialPlugins.ps1'
    subprocess.run(['pwsh', '-NoProfile', '-NonInteractive', '-File', str(script),
                    '-VerifyPayload' if payload else '-Verify'], check=True)


def installer_entries(relative_path):
    """Preserve a disabled main plugin on upgrade; its detached signature keeps the canonical name."""
    rel = Path(relative_path)
    directory = '{app}' if str(rel.parent) == '.' else '{app}\\' + str(rel.parent)
    flags = ('onlyifdoesntexist uninsneveruninstall'
             if rel.parts[0] == 'Plugins' and rel.suffix.lower() == '.ini' else 'ignoreversion')
    entry = f'Source: "{{#PayloadDir}}\\{rel}"; DestDir: "{directory}"; Flags: {flags}'
    if rel.as_posix() == MAIN_PLUGIN:
        yield entry + '; Check: not KeepMainPluginDisabled'
        yield entry + f'; DestName: "{rel.name}.disabled"; Check: KeepMainPluginDisabled'
    else:
        yield entry
