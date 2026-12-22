#ifndef AppBinary
  #define AppBinary AddBackslash(SourcePath) + "dist\ClipToolset.exe"
#endif
#define ClipToolsetVersion GetVersionNumbersString(AppBinary)

[Setup]
AppId={{67D0EEC8-3504-4216-B9F5-96231EC7CE4F}
AppName=ClipToolset
AppVersion={#ClipToolsetVersion}
VersionInfoVersion={#ClipToolsetVersion}
VersionInfoProductName=ClipToolset
DefaultDirName={localappdata}\Programs\ClipToolset
DefaultGroupName=ClipToolset
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.17763
AppMutex=Local\ClipToolset.History
UninstallDisplayIcon={app}\ClipToolset.exe
SetupIconFile=assets\icons\cliptoolset.ico
OutputDir=dist
OutputBaseFilename=ClipToolset-Setup
WizardStyle=modern
Compression=lzma
SolidCompression=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Tasks]
Name: "autostart"; Description: "Запускать ClipToolset при входе в Windows"; Flags: unchecked

[Files]
Source: "{#AppBinary}"; DestDir: "{app}"; DestName: "ClipToolset.exe"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\ClipToolset"; Filename: "{app}\ClipToolset.exe"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  RunName = 'ClipToolset';

function AppCommand(): String;
begin
  Result := '"' + ExpandConstant('{app}\ClipToolset.exe') + '"';
end;

procedure RemoveOwnAutostart();
var
  Existing: String;
begin
  if RegQueryStringValue(HKCU, RunKey, RunName, Existing) and
     (CompareText(Existing, AppCommand()) = 0) then
    RegDeleteValue(HKCU, RunKey, RunName);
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
begin
  if Step = usUninstall then
    RemoveOwnAutostart();
end;
