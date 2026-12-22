#ifndef AppBinary
  #define AppBinary AddBackslash(SourcePath) + "dist\ClipToolset.exe"
#endif
#define ClipToolsetVersion GetVersionNumbersString(AppBinary)

[Setup]
AppId={{67D0EEC8-3504-4216-B9F5-96231EC7CE4F}
AppName=ClipToolset
AppVersion={#ClipToolsetVersion}
AppPublisher=ClipToolset
AppPublisherURL=https://github.com/psysht/ClipToolset
AppSupportURL=https://github.com/psysht/ClipToolset/issues
AppUpdatesURL=https://github.com/psysht/ClipToolset/releases
VersionInfoVersion={#ClipToolsetVersion}
VersionInfoProductName=ClipToolset
DefaultDirName={localappdata}\Programs\ClipToolset
DefaultGroupName=ClipToolset
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
CloseApplications=no
UninstallDisplayIcon={app}\ClipToolset.exe
UninstallDisplayName=ClipToolset
SetupIconFile=assets\icons\cliptoolset.ico
OutputDir=dist
OutputBaseFilename=ClipToolset-Setup
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
Name: "autostart"; Description: "Запускать ClipToolset при входе в Windows"; Check: HasOwnAutostart
Name: "autostart"; Description: "Запускать ClipToolset при входе в Windows"; Flags: unchecked; Check: not HasOwnAutostart

[Files]
Source: "{#AppBinary}"; DestDir: "{app}"; DestName: "ClipToolset.exe"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\ClipToolset"; Filename: "{app}\ClipToolset.exe"
Name: "{autodesktop}\ClipToolset"; Filename: "{app}\ClipToolset.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ClipToolset.exe"; Description: "Запустить ClipToolset"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunName = 'ClipToolset';
  AppMutexName = 'Local\ClipToolset.History';

function AppCommand(): String;
begin
  Result := '"' + ExpandConstant('{app}\ClipToolset.exe') + '"';
end;

function HasOwnAutostart(): Boolean;
var
  Existing: String;
begin
  Result := RegQueryStringValue(HKCU, RunKey, RunName, Existing) and
            (CompareText(Existing, AppCommand()) = 0);
end;

procedure RemoveOwnAutostart();
begin
  if HasOwnAutostart() then
    RegDeleteValue(HKCU, RunKey, RunName);
end;

procedure StopRunningClipToolset();
var
  QuitMsg: Longint;
  StepIndex: Integer;
  ExitCode: Integer;
begin
  if not CheckForMutexes(AppMutexName) then
    Exit;

  QuitMsg := RegisterWindowMessage('ClipToolset.Quit');
  if QuitMsg <> 0 then
    PostBroadcastMessage(QuitMsg, 0, 0);

  for StepIndex := 1 to 25 do
  begin
    if not CheckForMutexes(AppMutexName) then
      Exit;
    Sleep(100);
  end;

  { Fallback for older versions prior to v1.2.1 }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM ClipToolset.exe', '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
  for StepIndex := 1 to 15 do
  begin
    if not CheckForMutexes(AppMutexName) then
      Break;
    Sleep(100);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  NeedsRestart := False;
  StopRunningClipToolset();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningClipToolset();
  Result := True;
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if Step = ssPostInstall then
  begin
    if WizardIsTaskSelected('autostart') then
    begin
      if not RegWriteStringValue(HKCU, RunKey, RunName, AppCommand()) then
        Log('Не удалось записать настройку автозапуска ClipToolset.');
    end
    else
      RemoveOwnAutostart();
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  DataDir: String;
begin
  if Step = usUninstall then
    RemoveOwnAutostart();

  if (Step = usPostUninstall) and (not UninstallSilent) then
  begin
    DataDir := ExpandConstant('{app}\data');
    if DirExists(DataDir) then
    begin
      if MsgBox('Удалить также локальную историю буфера обмена и сохранённые шаблоны ClipToolset?',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
        RemoveDir(ExpandConstant('{app}'));
      end;
    end;
  end;
end;
