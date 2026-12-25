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
DefaultDirName={autopf}\ClipToolset
DefaultGroupName=ClipToolset
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
UsePreviousPrivileges=no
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
Name: "autostart"; Description: "Запускать ClipToolset при входе в Windows"; Check: (not IsAdminInstallMode) and HasOwnAutostart
Name: "autostart"; Description: "Запускать ClipToolset при входе в Windows"; Flags: unchecked; Check: (not IsAdminInstallMode) and (not HasOwnAutostart)

[Files]
Source: "{#AppBinary}"; DestDir: "{app}"; DestName: "ClipToolset.exe"; Flags: ignoreversion
Source: "LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "docs\*.md"; DestDir: "{app}\docs"; Flags: ignoreversion
Source: "docs\images\*"; DestDir: "{app}\docs\images"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\ClipToolset"; Filename: "{app}\ClipToolset.exe"
Name: "{autodesktop}\ClipToolset"; Filename: "{app}\ClipToolset.exe"; Tasks: desktopicon

[UninstallDelete]
Type: files; Name: "{app}\ClipToolset.install-mode"

[Run]
Filename: "{app}\ClipToolset.exe"; Description: "Запустить ClipToolset"; Flags: nowait postinstall skipifsilent
Filename: "{app}\ClipToolset.exe"; Flags: nowait runasoriginaluser; Check: HasAutoRunParameter

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunName = 'ClipToolset';
  AppMutexName = 'Local\ClipToolset.History';

function HasAutoRunParameter(): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/AUTORUN=1') = 0 then
    begin
      Result := True;
      Exit;
    end;
end;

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

function StopRunningClipToolset(): Boolean;
var
  QuitMsg: Longint;
  StepIndex: Integer;
begin
  Result := True;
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

  Result := not CheckForMutexes(AppMutexName);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  NeedsRestart := False;
  if StopRunningClipToolset() then
    Result := ''
  else
    Result := 'Закройте ClipToolset и повторите установку.';
end;

function InitializeUninstall(): Boolean;
begin
  Result := StopRunningClipToolset();
  if not Result then
    MsgBox('Закройте ClipToolset и повторите удаление.', mbError, MB_OK);
end;

procedure CurStepChanged(Step: TSetupStep);
begin
  if Step = ssPostInstall then
  begin
    if not SaveStringToFile(ExpandConstant('{app}\ClipToolset.install-mode'),
      IntToStr(Ord(IsAdminInstallMode)), False) then
      RaiseException('Не удалось сохранить режим установки ClipToolset.');
    if IsAdminInstallMode then
      Exit;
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
begin
  if (Step = usUninstall) and (not IsAdminInstallMode) then
    RemoveOwnAutostart();
end;
