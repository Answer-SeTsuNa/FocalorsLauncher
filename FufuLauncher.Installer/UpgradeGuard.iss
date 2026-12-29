{ Included in [Code]. Keep the checks local to the selected installation.
  Inno's global CloseApplications can also shut down unrelated holders in silent mode. }
type
  TGuardTime = record
    Low, High: Cardinal;
  end;
  TRestartProcess = record
    PID: Cardinal;
    Started: TGuardTime;
  end;

var
  ReplaceTargets: TArrayOfString;

function OpenExistingFile(Name: String; Access, Share: Cardinal; Security: THandle;
  Disposition, Flags: Cardinal; Template: THandle): THandle;
  external 'CreateFileW@kernel32.dll stdcall';
function GuardCloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
function NextLauncherWindow(Parent, Previous: HWND; ClassName: String; Title: THandle): HWND;
  external 'FindWindowExW@user32.dll stdcall';
function WindowProcess(Window: HWND; var PID: Cardinal): Cardinal;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function OpenForQuery(Access: Cardinal; Inherit: Integer; PID: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function ProcessImage(Process: THandle; Flags: Cardinal; Name: String; var Size: Cardinal): Boolean;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function ProcessTimes(Process: THandle; var Started, Ended, Kernel, User: TGuardTime): Boolean;
  external 'GetProcessTimes@kernel32.dll stdcall';
function RmStartSession(var Session: Cardinal; Flags: Cardinal; Key: String): Cardinal;
  external 'RmStartSession@{sys}\rstrtmgr.dll stdcall delayload';
function RmRegisterResources(Session, FileCount: Cardinal; Files: THandle;
  AppCount: Cardinal; var App: TRestartProcess; ServiceCount: Cardinal; Services: THandle): Cardinal;
  external 'RmRegisterResources@{sys}\rstrtmgr.dll stdcall delayload';
function RmShutdown(Session, Flags: Cardinal; Callback: THandle): Cardinal;
  external 'RmShutdown@{sys}\rstrtmgr.dll stdcall delayload';
function RmEndSession(Session: Cardinal): Cardinal;
  external 'RmEndSession@{sys}\rstrtmgr.dll stdcall delayload';

{ Include hidden tray windows. Match the full EXE path, then capture the creation
  time under the same handle so a recycled PID cannot target a different app. }
function FindInstalledLauncher(var App: TRestartProcess): Boolean;
var
  W: HWND;
  Process: THandle;
  Exe, Name: String;
  Size: Cardinal;
  Ended, Kernel, User: TGuardTime;
begin
  Result := False;
  Exe := ExpandConstant('{app}\FufuLauncher.exe');
  if not FileExists(Exe) then Exit;
  W := 0;
  repeat
    W := NextLauncherWindow(0, W, 'WinUIDesktopWin32WindowClass', 0);
    if W = 0 then Exit;
    if WindowProcess(W, App.PID) <> 0 then
    begin
      Process := OpenForQuery($1000, 0, App.PID); { PROCESS_QUERY_LIMITED_INFORMATION }
      if Process <> 0 then
      try
        Size := 32768;
        SetLength(Name, Size);
        if ProcessImage(Process, 0, Name, Size) then
          if CompareText(Copy(Name, 1, Size), Exe) = 0 then
          begin
            Result := ProcessTimes(Process, App.Started, Ended, Kernel, User);
            Exit;
          end;
      finally
        GuardCloseHandle(Process);
      end;
    end;
  until False;
end;

procedure RequestLauncherExit(var App: TRestartProcess);
var
  Session, Status: Cardinal;
  Key: String;
  Current: TRestartProcess;
begin
  { The user may have quit or restarted the app while the prompt was open. }
  if not FindInstalledLauncher(Current) then Exit;
  if (Current.PID <> App.PID) or (Current.Started.Low <> App.Started.Low) or
    (Current.Started.High <> App.Started.High) then Exit;
  try
    SetLength(Key, 33);
    Status := RmStartSession(Session, 0, Key);
    if Status = 0 then
    try
      { Never register a list of DLL owners here. Only the verified process may exit. }
      Status := RmRegisterResources(Session, 0, 0, 1, App, 0, 0);
      if Status = 0 then Status := RmShutdown(Session, 0, 0); { no force }
    finally
      RmEndSession(Session);
    end;
    Log('Launcher exit request status: ' + IntToStr(Status));
  except
    Log('Normal exit unavailable. Manual tray exit required.');
  end;
end;

function UpgradeBlockReason: Integer;
var
  I: Integer;
  H: THandle;
  Path, Base: String;
begin
  Result := 0;
#ifdef WithPlugins
  { A new installation starts in standard mode. Preserve an existing active Lite DLL. }
  LitePluginWasDisabled := not FileExists(ExpandConstant(LitePluginBase + '.dll'));
  MainPluginWasDisabled := not FileExists(ExpandConstant(MainPluginBase + '.dll')) and
    ((not LitePluginWasDisabled) or FileExists(ExpandConstant(MainPluginBase + '.dll.disabled')) or
      FileExists(ExpandConstant(MainPluginBase + '.disabled')));
#endif
  Base := AddBackslash(ExpandConstant('{app}'));
  if not DirExists(Base) then Exit;
  if GetArrayLength(ReplaceTargets) = 0 then
  begin
    ExtractTemporaryFile('replace-targets.txt');
    if not LoadStringsFromFile(ExpandConstant('{tmp}\replace-targets.txt'), ReplaceTargets)
      or (GetArrayLength(ReplaceTargets) = 0) then
      RaiseException('无法读取安装文件清单，请重新获取安装程序。');
  end;
  for I := 0 to GetArrayLength(ReplaceTargets) - 1 do
  begin
    Path := Base + ReplaceTargets[I];
#ifdef WithPlugins
    if MainPluginWasDisabled and (CompareText(Path, ExpandConstant(MainPluginBase + '.dll')) = 0) then
      Path := Path + '.disabled';
    if LitePluginWasDisabled and (CompareText(Path, ExpandConstant(LitePluginBase + '.dll')) = 0) then
      Path := Path + '.disabled';
#endif
    { Request write + delete access with full sharing and OPEN_EXISTING.
      Do not create, truncate, rename, delete or change attributes. }
    H := OpenExistingFile(Path, $40010000, 7, 0, 3, 0, 0);
    if H = THandle(-1) then
    begin
      Result := DLLGetLastError;
      if (Result <> 2) and (Result <> 3) then
      begin
        Log('Upgrade blocked: ' + ExtractFileName(Path) + ' (' + IntToStr(Result) + ')');
        Exit;
      end;
      Result := 0; { The target or its parent does not exist yet. }
    end
    else GuardCloseHandle(H);
  end;
end;

function CheckUpgradeReady: String;
var
  App: TRestartProcess;
  Requested: Boolean;
  Choice, Reason: Integer;
  Heading, Advice: String;
begin
  Requested := False;
  Result := '安装已暂停。处理完成后，请返回上一步再安装。';
  repeat
    Reason := UpgradeBlockReason;
    if Reason = 0 then
    begin
      Result := '';
      Exit;
    end;
    if WizardSilent then Exit;
    if (Reason = 32) and not Requested and FindInstalledLauncher(App) then
    begin
      Choice := TaskDialogMsgBox('芙卡洛斯启动器仍在运行',
        '请先保存设置。退出启动器后才能更新文件。' + #13#10 +
        '也可右键点击托盘图标，选择“退出”后重试。',
        mbConfirmation, MB_YESNOCANCEL, ['退出启动器并继续', '已手动退出，重试', '暂不安装'], 0);
      if (Choice <> IDYES) and (Choice <> IDNO) then Exit;
      if Choice = IDYES then
      begin
        Requested := True;
        RequestLauncherExit(App);
      end;
    end
    else
    begin
      if (Reason = 32) or (Reason = 33) then
      begin
        Heading := '启动器文件仍在使用中';
        Advice := '请退出游戏，并从系统托盘退出启动器后重试。' + #13#10 +
          '如果仍有文件被占用，请重启电脑后再安装。';
      end
      else
      begin
        Heading := '暂时无法替换安装目录中的文件';
        Advice := '请检查文件是否只读，以及安装目录的写入权限。' + #13#10 +
          '关闭正在使用这些文件的程序后，点击“重试”。';
      end;
      if TaskDialogMsgBox(Heading, Advice, mbError, MB_RETRYCANCEL, ['重试', '暂不安装'], 0) <> IDRETRY then Exit;
    end;
  until False;
end;
