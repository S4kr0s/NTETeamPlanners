; The setup: for one person, without an administrator. build.ps1 passes Version, Files and Out.
#define App "NTE Planner"

[Setup]
AppId={{B0C7E9B4-5D0E-4C55-9A53-2F7B1E6D8C37}
AppName={#App}
AppVersion={#Version}
AppPublisher=Sakros
AppPublisherURL=https://github.com/S4kr0s/NTETeamPlanners
VersionInfoVersion={#Version}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#App}
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
ShowLanguageDialog=no
WizardStyle=modern dynamic
SetupIconFile=..\app\app.ico
UninstallDisplayIcon={app}\{#App}.exe
UninstallDisplayName={#App}
CloseApplications=no
Compression=lzma2/max
SolidCompression=yes
OutputDir={#Out}
OutputBaseFilename=NTEPlanner-{#Version}-Setup

[Languages]
Name: en; MessagesFile: compiler:Default.isl
Name: de; MessagesFile: compiler:Languages\German.isl

[CustomMessages]
en.Data=Also delete what the app saved: your scanned account, saved builds and teams?
de.Data=Auch löschen, was die App gespeichert hat: deinen gescannten Account, gespeicherte Builds und Teams?
en.Running={#App} could not be closed. Close it and try again.
de.Running={#App} ließ sich nicht schließen. Schließe es und versuche es noch einmal.

[InstallDelete]
; A newer .NET may no longer have some of the old files.
Type: files; Name: {app}\*.dll

[Files]
Source: {#Files}\*; DestDir: {app}; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: {autoprograms}\{#App}; Filename: {app}\{#App}.exe
Name: {autodesktop}\{#App}; Filename: {app}\{#App}.exe; Check: not Again

[Run]
Filename: {app}\{#App}.exe; Description: {cm:LaunchProgram,{#App}}; Flags: nowait postinstall skipifsilent
Filename: {app}\{#App}.exe; Flags: nowait; Check: Updating

[Code]
var Before: Boolean;

function Updating: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

{ An update does not bring back a desktop shortcut that was deleted. }
function Again: Boolean;
begin
  Result := Before;
end;

function Quit: Boolean;
var Code: Integer; App: String;
begin
  App := ExpandConstant('{app}\{#App}.exe');
  Result := not FileExists(App) or (Exec(App, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Before := FileExists(ExpandConstant('{app}\{#App}.exe'));
  if not Quit then Result := CustomMessage('Running');
end;

function InitializeUninstall: Boolean;
begin
  Result := Quit;
  if not Result then SuppressibleMsgBox(CustomMessage('Running'), mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if (Step = usPostUninstall) and not UninstallSilent and (MsgBox(CustomMessage('Data'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    DelTree(ExpandConstant('{localappdata}\{#App}'), True, True, True);
end;
