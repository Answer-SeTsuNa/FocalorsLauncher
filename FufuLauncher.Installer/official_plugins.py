"""Release-only plugin inputs. Never import binaries or trust decisions from a desktop install."""
from pathlib import Path
import subprocess

MAIN_PLUGIN = 'Plugins/FuFuPlugin/FufuLauncher.UnlockerIsland.dll'
LITE_NAME = 'YuanShen-UnlockerLite'
LITE_PLUGIN = f'Plugins/{LITE_NAME}/{LITE_NAME}.dll'
LITE_DEFAULTS = {
    f'Plugins/{LITE_NAME}/Config.ini': 'src/Config/Config.ini',
    'LICENSE-UnlockerLite.txt': 'LICENSE',
    'LICENSE-UnlockerLite-MinHook.txt': 'src/MinHook/LICENSE.txt',
}
# The distributor supplies three modules. Lite is a separately reviewed, signed build.
MODULES = ('Launcher.dll', 'Launcher_2.exe', MAIN_PLUGIN)
SIGNATURES = {name + '.sig' for name in (*MODULES, LITE_PLUGIN)}
PLUGIN_FILES = {*MODULES, *SIGNATURES, 'LICENSE-NativePlugin.txt', LITE_PLUGIN, *LITE_DEFAULTS}
PLUGIN_SWITCHES = {MAIN_PLUGIN: 'KeepMainPluginDisabled', LITE_PLUGIN: 'KeepLitePluginDisabled'}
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
    """Keep each plugin in its selected state. Signatures retain their canonical names."""
    rel = Path(relative_path)
    directory = '{app}' if str(rel.parent) == '.' else '{app}\\' + str(rel.parent)
    flags = ('onlyifdoesntexist uninsneveruninstall'
             if preserve_config(rel) else 'ignoreversion')
    entry = f'Source: "{{#PayloadDir}}\\{rel}"; DestDir: "{directory}"; Flags: {flags}'
    check = PLUGIN_SWITCHES.get(rel.as_posix())
    if check:
        yield entry + f'; Check: not {check}'
        yield entry + f'; DestName: "{rel.name}.disabled"; Check: {check}'
    else:
        yield entry
