#ifndef WorkDir
  #error WorkDir must point to artifacts/installer
#endif
#define PayloadDir WorkDir + "\Payload"
#define PrereqDir WorkDir + "\downloads"
#ifndef LocalVersion
  #error LocalVersion must be provided by BuildInstaller.ps1
#endif
#define AppTitle "芙卡洛斯启动器 V" + LocalVersion + "（芙芙启动器1.7.3.0 · 离线本地版）"

[Setup]
AppId={{B103D233-7C9C-40A5-AE33-D0CF95489B42}
AppName={#AppTitle}
AppVersion={#LocalVersion}
AppVerName={#AppTitle}
AppPublisher=芙卡洛斯启动器
VersionInfoVersion={#LocalVersion}.0
VersionInfoDescription={#AppTitle} 安装程序
DefaultDirName={localappdata}\Programs\FufuLauncher.LocalV4
DisableProgramGroupPage=no
DefaultGroupName={#AppTitle}
DisableWelcomePage=no
DisableDirPage=no
UsePreviousAppDir=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..
OutputBaseFilename=芙卡洛斯启动器-离线本地版V{#LocalVersion}-安装包
SetupIconFile={#PayloadDir}\Assets\WindowIcon.ico
UninstallDisplayIcon={app}\FufuLauncher.exe
UninstallDisplayName={#AppTitle}
CreateUninstallRegKey=not IsValidationMode
Uninstallable=yes
; UpgradeGuard requests a normal shutdown of this installation only, with consent.
; Never auto-close unrelated programs (including a running game) in silent mode.
CloseApplications=no
RestartApplications=no
Compression=lzma2/normal
SolidCompression=yes
LZMAUseSeparateProcess=yes
WizardStyle=modern
ShowLanguageDialog=no
InfoBeforeFile=InstallerReadme.txt

[Languages]
Name: "zhcn"; MessagesFile: "ChineseSimplified.isl"

[Files]
Source: "{#WorkDir}\replace-targets.txt"; Flags: dontcopy noencryption
#include WorkDir + "\payload-files.iss"
Source: "{#PrereqDir}\windowsdesktop-runtime-win-x64.exe"; Flags: dontcopy noencryption
Source: "{#PrereqDir}\vc_redist.x64.exe"; Flags: dontcopy noencryption
Source: "{#PrereqDir}\MicrosoftEdgeWebView2RuntimeInstallerX64.exe"; Flags: dontcopy noencryption

[InstallDelete]
; Remove only retired application resources. Do not modify Windows certificate stores.
Type: files; Name: "{app}\Views\Pages\PluginStorePage.xbf"
Type: files; Name: "{app}\Views\Windows\PluginInstallWindow.xbf"
Type: files; Name: "{app}\Views\Windows\DeviceInfoWindow.xbf"
Type: files; Name: "{app}\Views\Windows\CommunityWindow.xbf"
Type: files; Name: "{app}\Views\Windows\PluginMirrorDownloadWindow.xbf"
Type: files; Name: "{app}\Views\Windows\ServiceOverviewWebWindow.xbf"
Type: files; Name: "{app}\MoonSharp.Interpreter.dll"
Type: files; Name: "{app}\Controls\ServiceResponseTimeGraph.xbf"
Type: files; Name: "{app}\Controls\ServiceUptimeGraph.xbf"
Type: files; Name: "{app}\Views\Windows\ServiceMonitorDetailWindow.xbf"
Type: files; Name: "{app}\Views\Windows\ServiceStatusWindow.xbf"
Type: files; Name: "{app}\Views\Windows\UpdateNotificationWindow.xbf"
Type: files; Name: "{app}\Assets\Trust\ModsIntermediateCA.cer"
Type: files; Name: "{app}\Assets\Trust\ModsManifestSigner.cer"
Type: files; Name: "{app}\Assets\Trust\ModsRootCA.cer"
Type: files; Name: "{app}\Assets\Trust\POLICY.txt"
Type: files; Name: "{app}\Assets\Trust\trust-manifest.json"
Type: files; Name: "{app}\Assets\Trust\trust-manifest.json.sig"
Type: dirifempty; Name: "{app}\Assets\Trust"

[Icons]
Name: "{autodesktop}\芙卡洛斯启动器"; Filename: "{app}\FufuLauncher.exe"; WorkingDir: "{app}"; IconFilename: "{app}\FufuLauncher.exe"; Check: not IsValidationMode
Name: "{group}\芙卡洛斯启动器"; Filename: "{app}\FufuLauncher.exe"; WorkingDir: "{app}"; IconFilename: "{app}\FufuLauncher.exe"; Check: not IsValidationMode

[Run]
Filename: "{app}\FufuLauncher.exe"; Description: "启动{#AppTitle}"; Flags: nowait postinstall skipifsilent unchecked; Check: not IsValidationMode

[Code]
#ifdef WithPlugins
const
  MainPluginBase = '{app}\Plugins\FuFuPlugin\FufuLauncher.UnlockerIsland';
  LitePluginBase = '{app}\Plugins\YuanShen-UnlockerLite\YuanShen-UnlockerLite';
#endif
var
  PrerequisiteRestart: Boolean;
  MainPluginWasDisabled: Boolean;
  LitePluginWasDisabled: Boolean;

function KeepMainPluginDisabled: Boolean;
begin
  Result := MainPluginWasDisabled;
end;

function KeepLitePluginDisabled: Boolean;
begin
  Result := LitePluginWasDisabled;
end;

#include "UpgradeGuard.iss"

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Recheck after prerequisite installers, before InstallDelete or any file copy. }
  if CurStep = ssInstall then
    if CheckUpgradeReady <> '' then Abort;
#ifdef WithPlugins
  if CurStep = ssPostInstall then
  begin
    { Retire older names only after both replacements succeeded. }
    DeleteFile(ExpandConstant(MainPluginBase + '.disabled'));
    if not MainPluginWasDisabled then
      DeleteFile(ExpandConstant(MainPluginBase + '.dll.disabled'));
    DeleteFile(ExpandConstant(LitePluginBase + '.disabled'));
    if not LitePluginWasDisabled then
      DeleteFile(ExpandConstant(LitePluginBase + '.dll.disabled'));
  end;
#endif
end;

function IsValidationMode: Boolean;
begin
  Result := ExpandConstant('{param:VALIDATE|0}') = '1';
end;

function HasDotNet8: Boolean;
var
  Found: TFindRec;
begin
  Result := FindFirst(ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\8.0.*'), Found);
  if Result then FindClose(Found);
end;

function HasVC: Boolean;
var
  Installed, Major, Minor: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Installed', Installed) and (Installed = 1);
  if Result then
  begin
    Result := RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Major', Major) and
      RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64', 'Minor', Minor) and
      ((Major > 14) or ((Major = 14) and (Minor >= 44)));
  end;
end;

function HasWebView2: Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(HKLM32, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version) or
    RegQueryStringValue(HKCU, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version);
  Result := Result and (Version <> '') and (Version <> '0.0.0.0');
end;

function InstallPrerequisite(const FileName, Parameters, DisplayName: String; Elevate: Boolean): String;
var
  ExitCode: Integer;
  Started: Boolean;
begin
  Result := '';
  ExtractTemporaryFile(FileName);
  WizardForm.StatusLabel.Caption := '正在安装 ' + DisplayName + '，请稍候…';
  if Elevate then
    Started := ShellExec('runas', ExpandConstant('{tmp}\') + FileName, Parameters, '', SW_HIDE, ewWaitUntilTerminated, ExitCode)
  else
    Started := Exec(ExpandConstant('{tmp}\') + FileName, Parameters, '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
  if not Started then Result := DisplayName + ' 未能启动安装，请允许管理员权限提示后重试。'
  else if (ExitCode = 3010) or (ExitCode = 1641) then PrerequisiteRestart := True
  else if ExitCode <> 0 then Result := DisplayName + ' 安装失败，错误码：' + IntToStr(ExitCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := CheckUpgradeReady;
  if Result <> '' then Exit;
  Log('Prerequisites: DotNet8=' + IntToStr(Ord(HasDotNet8)) + '; VC=' + IntToStr(Ord(HasVC)) + '; WebView2=' + IntToStr(Ord(HasWebView2)));
  if not HasDotNet8 then
    Result := InstallPrerequisite('windowsdesktop-runtime-win-x64.exe', '/install /quiet /norestart', '.NET 8 桌面运行时', True);
  if Result <> '' then Exit;
  if not HasVC then
    Result := InstallPrerequisite('vc_redist.x64.exe', '/install /quiet /norestart', 'Visual C++ x64 运行库', True);
  if Result <> '' then Exit;
  if not HasWebView2 then
    Result := InstallPrerequisite('MicrosoftEdgeWebView2RuntimeInstallerX64.exe', '/silent /install', 'WebView2 运行时', False);
end;

function NeedRestart: Boolean;
begin
  Result := PrerequisiteRestart;
end;

procedure InitializeWizard;
var
  TestX, TestY, TestWidth, TestHeight: Integer;
begin
  if ExpandConstant('{param:TESTSCREEN|0}') = '1' then
  begin
    TestX := StrToIntDef(ExpandConstant('{param:TESTX|-3857}'), -3857);
    TestY := StrToIntDef(ExpandConstant('{param:TESTY|2984}'), 2984);
    TestWidth := StrToIntDef(ExpandConstant('{param:TESTWIDTH|3840}'), 3840);
    TestHeight := StrToIntDef(ExpandConstant('{param:TESTHEIGHT|1100}'), 1100);
    WizardForm.Position := poDesigned;
    WizardForm.Left := TestX + (TestWidth - WizardForm.Width) div 2;
    WizardForm.Top := TestY + (TestHeight - WizardForm.Height) div 2;
  end;
end;
