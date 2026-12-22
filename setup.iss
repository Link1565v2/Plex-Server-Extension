; Plex Server Extension's installer, built by publish.ps1. For this Windows user only, no admin; the person picks the folder.
; Uninstalling leaves the backups, and the settings in %LOCALAPPDATA%\Plex Backup.
; It was called Plex Backup until 1.6.0. The same Id, so this updates that one: its program file and shortcuts go, and
; its Start With Windows entry is carried over.
; Setup closes a Plex Server Extension that's running by itself (PlexServerExtension.exe --quit), once Install is pressed, and opens it again
; afterwards. One that's busy is never closed: Setup says so and offers to try again (a silent one stops).
#ifndef RunningMutex
  #define RunningMutex "PlexBackupRunning"
#endif
#ifndef Id
  ; (Id for Windows, doubled brace and all; IdKey as it is in the registry)
  #define IdKey "{3B0E6A57-5D0C-4C1B-9E0F-7A41C2D98F16}"
  #define Id "{{3B0E6A57-5D0C-4C1B-9E0F-7A41C2D98F16}"
#endif
#ifndef RunValue
  #define RunValue "Plex Server Extension"
#endif
#ifndef OldRunValue
  #define OldRunValue "Plex Backup"
#endif
#ifndef OutName
  #define OutName "PlexServerExtensionSetup"
#endif

[Setup]
AppId={#Id}
AppName=Plex Server Extension
AppVersion={#AppVersion}
AppVerName=Plex Server Extension {#AppVersion}
AppPublisher=Plex Server Extension
DefaultDirName={autopf}\Plex Server Extension
DisableDirPage=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=dist
OutputBaseFilename={#OutName}
SetupIconFile=src\app.ico
UninstallDisplayIcon={app}\PlexServerExtension.exe
CloseApplications=no
WizardStyle=modern

[Tasks]
Name: startmenu; Description: "Put Plex Server Extension in the Start menu"
Name: desktopicon; Description: "Put Plex Server Extension on the desktop"; Flags: unchecked

Name: "startup"; Description: "Start Plex Server Extension with Windows (in the tray)"

[Files]
Source: "dist\PlexServerExtension.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\matching\*"; DestDir: "{app}\matching"; Flags: ignoreversion recursesubdirs

[InstallDelete]
Type: filesandordirs; Name: "{app}\matching"
Type: files; Name: "{app}\PlexBackup.exe"
Type: files; Name: "{userprograms}\Plex Backup.lnk"
Type: files; Name: "{userdesktop}\Plex Backup.lnk"

[Icons]
Name: "{userprograms}\Plex Server Extension"; Filename: "{app}\PlexServerExtension.exe"; Tasks: startmenu
Name: "{userdesktop}\Plex Server Extension"; Filename: "{app}\PlexServerExtension.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PlexServerExtension.exe"; Description: "Open Plex Server Extension"; Flags: nowait postinstall skipifsilent

[Registry]
; (Start With Windows is written in CurStepChanged, and is the app's own setting afterwards: only taken away here)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#RunValue}"; Flags: uninsdeletevalue dontcreatekey

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

var
  WasClosed, Updating, TasksSeen: Boolean;

function StartsNow: Boolean;
begin
  Result := RegValueExists(HKCU, RunKey, '{#RunValue}') or RegValueExists(HKCU, RunKey, '{#OldRunValue}');
end;

function InitializeSetup: Boolean;
begin
  Updating := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#IdKey}_is1');
  Result := True;
end;

// An update shows what's chosen now: it may have been changed in the app since the last setup.
procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID <> wpSelectTasks) or TasksSeen then Exit;
  TasksSeen := True;
  if not Updating then Exit;
  if StartsNow then WizardSelectTasks('startup') else WizardSelectTasks('!startup');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Wanted: Boolean;
begin
  if CurStep <> ssPostInstall then Exit;
  // (a silent update asks nothing, so it stays as it was)
  if Updating and not TasksSeen then Wanted := StartsNow else Wanted := WizardIsTaskSelected('startup');
  if Wanted then
    RegWriteStringValue(HKCU, RunKey, '{#RunValue}', ExpandConstant('"{app}\PlexServerExtension.exe" --hidden'))
  else
    RegDeleteValue(HKCU, RunKey, '{#RunValue}');
  RegDeleteValue(HKCU, RunKey, '{#OldRunValue}');
end;

// Empty once Plex Server Extension isn't running; else why it still is.
function CloseRunning(Exe: String): String;
var
  Code: Integer;
begin
  Result := '';
  if not CheckForMutexes('{#RunningMutex}') then Exit;
  if not Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := 3;
  Log('Plex Server Extension --quit: ' + IntToStr(Code));
  if Code = 0 then WasClosed := True
  else if Code = 2 then
    Result := 'Plex Server Extension is busy: a backup, restore or clean-up is running, or one of its windows is waiting for an answer. It''s been left running.' + #13#10#13#10 + 'Try again when it''s finished.'
  else if CheckForMutexes('{#RunningMutex}') then
    Result := 'Plex Server Extension is running, and this older version can''t be closed from here. Right-click its icon in the system tray, choose Quit, then try again.';
end;

function CloseOrAsk(Exe: String; Silent: Boolean): String;
begin
  repeat
    Result := CloseRunning(Exe);
  until (Result = '') or Silent or (MsgBox(Result, mbInformation, MB_RETRYCANCEL) <> IDRETRY);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not CheckForMutexes('{#RunningMutex}') then Exit;
  ExtractTemporaryFile('PlexServerExtension.exe');
  Result := CloseOrAsk(ExpandConstant('{tmp}\PlexServerExtension.exe'), WizardSilent);
end;

// It was running before, so it is again, whether or not the window's wanted (and if Setup was stopped part way).
procedure DeinitializeSetup;
var
  Code: Integer;
  Exe: String;
begin
  if not WasClosed then Exit;
  Exe := ExpandConstant('{app}\PlexServerExtension.exe');
  if not FileExists(Exe) then Exe := ExpandConstant('{app}\PlexBackup.exe');
  if FileExists(Exe) and not CheckForMutexes('{#RunningMutex}') then Exec(Exe, '--hidden', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

function InitializeUninstall: Boolean;
begin
  Result := CloseOrAsk(ExpandConstant('{app}\PlexServerExtension.exe'), UninstallSilent) = '';
end;
