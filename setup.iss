; StormKeeper's installer, built by publish.ps1. For this Windows user only, no admin; the person picks the folder.
; Uninstalling leaves the backups, and the settings in %LOCALAPPDATA%\Plex Backup.
; It was called Plex Backup until 1.6.0, then Plex Server Extension until 1.13.0. The same Id, so this updates those: their
; program files and shortcuts go, and their Start With Windows entry is carried over.
; Setup closes a StormKeeper that's running by itself (StormKeeper.exe --quit), once Install is pressed, and opens it again
; afterwards. One that's busy is never closed: Setup says so and offers to try again (a silent one stops).
; Where Microsoft's .NET Desktop Runtime is missing, Setup offers to download and install it (a tick box with the other choices).
; Until it's there nothing is changed, and a silent Setup, an update among them, never downloads it or asks: it stops.
#include "tools\dotnet.iss"
#define DotNet ".NET " + DotNetMajor + " Desktop Runtime"
#ifndef DotNetVerb
  ; (it's for the whole PC, so Windows asks for permission. A test runs a stand-in, which asks for none)
  #define DotNetVerb "runas"
  #define DotNetArgs "/install /quiet /norestart"
#endif
#ifndef RunningMutex
  #define RunningMutex "PlexBackupRunning"
#endif
#ifndef Id
  ; (the old shortcuts are only the real one's to take away, never a test setup's)
  #define TheRealOne
  ; (Id for Windows, doubled brace and all; IdKey as it is in the registry)
  #define IdKey "{3B0E6A57-5D0C-4C1B-9E0F-7A41C2D98F16}"
  #define Id "{{3B0E6A57-5D0C-4C1B-9E0F-7A41C2D98F16}"
#endif
#ifndef RunValue
  #define RunValue "StormKeeper"
#endif
; (a test setup says its own for both of these, or it would take away the real one's)
#ifndef OldRunValue
  #define OldRunValue "Plex Server Extension"
#endif
#ifndef OlderRunValue
  #define OlderRunValue "Plex Backup"
#endif
#ifndef OutName
  #define OutName "StormKeeperSetup"
#endif

[Setup]
AppId={#Id}
AppName=StormKeeper
AppVersion={#AppVersion}
AppVerName=StormKeeper {#AppVersion}
AppPublisher=StormKeeper
DefaultDirName={autopf}\StormKeeper
DisableDirPage=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=dist
OutputBaseFilename={#OutName}
SetupIconFile=src\app.ico
UninstallDisplayIcon={app}\StormKeeper.exe
CloseApplications=no
WizardStyle=modern
; ffmpeg.exe and ffprobe.exe are 110 MB each and nearly the same: packed as one, with a dictionary that reaches from one to the
; other, the second takes next to no room (about 44 MB in all, not 70).
SolidCompression=yes
LZMAUseSeparateProcess=yes
LZMADictionarySize=131072

[Tasks]
Name: dotnet; Description: "Install Microsoft's {#DotNet}, which StormKeeper needs and this PC doesn't have ({#DotNetMB} MB download, for everyone on this PC; Windows asks for permission)"; Check: NeedsDotNet
Name: startmenu; Description: "Put StormKeeper in the Start menu"
Name: desktopicon; Description: "Put StormKeeper on the desktop"; Flags: unchecked

Name: "startup"; Description: "Start StormKeeper with Windows (in the tray)"

[Files]
; (first, as Setup takes it out before the rest, to close one that's running)
Source: "dist\StormKeeper.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\matching\*"; DestDir: "{app}\matching"; Flags: ignoreversion recursesubdirs
; (for Stereo Sound. No task of its own: 1.13.0 updates itself with /MERGETASKS="!ffmpeg", which would leave it out)
Source: "dist\ffmpeg\*"; DestDir: "{app}\ffmpeg"; Flags: ignoreversion

[InstallDelete]
Type: filesandordirs; Name: "{app}\matching"
Type: files; Name: "{app}\PlexBackup.exe"
Type: files; Name: "{app}\PlexServerExtension.exe"
#ifdef TheRealOne
Type: files; Name: "{userprograms}\Plex Backup.lnk"
Type: files; Name: "{userdesktop}\Plex Backup.lnk"
Type: files; Name: "{userprograms}\Plex Server Extension.lnk"
Type: files; Name: "{userdesktop}\Plex Server Extension.lnk"
#endif

[UninstallDelete]
Type: filesandordirs; Name: "{app}\ffmpeg"

[Icons]
Name: "{userprograms}\StormKeeper"; Filename: "{app}\StormKeeper.exe"; Tasks: startmenu
Name: "{userdesktop}\StormKeeper"; Filename: "{app}\StormKeeper.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\StormKeeper.exe"; Description: "Open StormKeeper"; Flags: nowait postinstall skipifsilent

[Registry]
; (Start With Windows is written in CurStepChanged, and is the app's own setting afterwards: only taken away here)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "{#RunValue}"; Flags: uninsdeletevalue dontcreatekey

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

var
  WasClosed, Updating, TasksSeen, RestartWanted: Boolean;
  DownloadPage: TDownloadWizardPage;
  InstallPage: TOutputMarqueeProgressWizardPage;

function StartsNow: Boolean;
begin
  Result := RegValueExists(HKCU, RunKey, '{#RunValue}') or RegValueExists(HKCU, RunKey, '{#OldRunValue}') or RegValueExists(HKCU, RunKey, '{#OlderRunValue}');
end;

// Where a program looks for .NET: the first of these there is, and nowhere else.
function DotNetFolder: String;
begin
  Result := GetEnv('DOTNET_ROOT_X64');
  if (Result <> '') and DirExists(Result) then Exit;
  Result := GetEnv('DOTNET_ROOT');
  if (Result <> '') and DirExists(Result) then Exit;
  if RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Result) and (Result <> '') then Exit;
  Result := ExpandConstant('{commonpf64}\dotnet');
  if IsArm64 then Result := Result + '\x64';
end;

// The newest finished version (not a preview) in this folder that has this file in it.
function Newest(Dir, Pattern, MustHave: String; var Version: Int64): Boolean;
var
  F: TFindRec;
  V: Int64;
begin
  Result := False;
  Dir := AddBackslash(Dir);
  if not FindFirst(Dir + Pattern, F) then Exit;
  try
    repeat
      if (F.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0) or not StrToVersion(F.Name, V) or not FileExists(Dir + F.Name + '\' + MustHave) then Continue;
      if Result and (ComparePackedVersion(V, Version) <= 0) then Continue;
      Version := V;
      Result := True;
    until not FindNext(F);
  finally
    FindClose(F);
  end;
end;

// The Desktop Runtime, and the two parts of .NET it can't do without. (The base runtime alone hasn't the first.)
function HasDotNet: Boolean;
var
  Dir: String;
  Desktop, Base, Host: Int64;
begin
  Dir := AddBackslash(DotNetFolder);
  Result := Newest(Dir + 'shared\Microsoft.WindowsDesktop.App', '{#DotNetMajor}.*', 'System.Windows.Forms.dll', Desktop)
    and Newest(Dir + 'shared\Microsoft.NETCore.App', '{#DotNetMajor}.*', 'coreclr.dll', Base) and (ComparePackedVersion(Base, Desktop) >= 0)
    and Newest(Dir + 'host\fxr', '*', 'hostfxr.dll', Host) and (ComparePackedVersion(Host, Base) >= 0);
end;

function NeedsDotNet: Boolean;
begin
  Result := not HasDotNet;
end;

// Looked for before anything's changed: without it the new version can't start, and an update would leave no backups running.
// Silent, nobody's there to choose, or to answer Windows. (The app looks for "Needs: " in the log, to say why: src\Handover.cs)
function InitializeSetup: Boolean;
begin
  Updating := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#IdKey}_is1');
  Result := HasDotNet or not WizardSilent;
  if not Result then Log('Needs: Microsoft''s {#DotNet} (x64)');
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage('Getting Microsoft''s {#DotNet}', 'StormKeeper needs it. It comes from Microsoft''s own site.', nil);
  InstallPage := CreateOutputMarqueeProgressPage('Installing Microsoft''s {#DotNet}', 'StormKeeper goes on next.');
end;

// Says why it isn't there, and offers the way to do it by hand.
procedure SayNoDotNet(Why: String);
var
  Code: Integer;
begin
  Log('.NET: ' + Why);
  if MsgBox(Why + #13#10#13#10 + 'StormKeeper can''t start without it, so nothing of StormKeeper''s has been changed.' + #13#10#13#10 +
    'Open Microsoft''s page to install it yourself? Choose the .NET Desktop Runtime, x64. You can leave this setup open and carry on once it''s installed.', mbConfirmation, MB_YESNO) = IDYES then
    ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/{#DotNetMajor}.0', '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

// Microsoft's setup for it, in {tmp}: only ever the one with the SHA-256 in tools\dotnet.iss.
function GetDotNet: Boolean;
var
  Why: String;
begin
  Result := False;
  DownloadPage.Clear;
  DownloadPage.Add('{#DotNetUrl}', 'dotnet-runtime.exe', '{#DotNetSha256}');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      Result := True;
    except
      Why := GetExceptionMessage;
    end;
  finally
    DownloadPage.Hide;
  end;
  if Result then Exit;
  if DownloadPage.AbortedByUser then begin Log('.NET: the download was stopped'); Exit; end;
  Log('.NET: ' + Why);
  // (Windows' own numbers: 12007 no such address, 12029 no connection, 12002 no answer, 12030 cut off)
  if Pos('(12007)', Why) > 0 then
    Why := 'Microsoft''s site couldn''t be reached to download its {#DotNet}. Is this PC connected to the internet?'
  else if (Pos('(12029)', Why) > 0) or (Pos('(12002)', Why) > 0) or (Pos('(12030)', Why) > 0) then
    Why := 'Microsoft''s site couldn''t be reached to download its {#DotNet}. Check the internet connection, and that a firewall or antivirus isn''t blocking this setup.'
  else if Pos(SetupMessage(msgVerificationFileHashIncorrect), Why) > 0 then
    Why := 'What was downloaded isn''t the file Microsoft made, so it wasn''t run. The network this PC is on may be blocking the download, or asking you to sign in first.'
  else
    Why := 'Microsoft''s {#DotNet} couldn''t be downloaded. The network this PC is on may be blocking it.' + #13#10 + '(' + Why + ')';
  SayNoDotNet(Why);
end;

// Runs it. Windows asks for permission first.
function InstallDotNet: Boolean;
var
  Code: Integer;
  Exe, Why: String;
  Held: TFileStream;
  Ran: Boolean;
begin
  Result := False;
  Exe := ExpandConstant('{tmp}\dotnet-runtime.exe');
  InstallPage.SetText('Windows asks for permission first. Then it takes a minute or so.', '');
  InstallPage.Show;
  try
    // (held from being checked until it's run, so what's checked is what runs)
    Held := TFileStream.Create(Exe, fmOpenRead or fmShareDenyWrite);
    try
      if CompareText(GetSHA256OfFile(Exe), '{#DotNetSha256}') <> 0 then RaiseException('it was changed after it was downloaded');
      InstallPage.Animate;
      Ran := ShellExec('{#DotNetVerb}', Exe, '{#DotNetArgs}', '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code);
    finally
      Held.Free;
    end;
  except
    Ran := True; Code := -1;
    Why := 'Microsoft''s {#DotNet} couldn''t be installed: ' + GetExceptionMessage + '.';
  end;
  InstallPage.Hide;
  DeleteFile(Exe);
  Log('.NET''s setup: ' + IntToStr(Code));
  Result := HasDotNet;
  // (3010, 1641: it's done, but Windows has to be restarted to finish)
  if (Code = 3010) or (Code = 1641) then begin
    RestartWanted := True;
    Why := 'Windows has to be restarted before Microsoft''s {#DotNet} is ready. Restart it, then run this setup again.';
  end;
  if Result then Exit;
  // (1223, 1602 and 800704C7: cancelled)
  if (Code = 1223) or (Code = 1602) or (Code = -2147023673) then
    Why := 'Microsoft''s {#DotNet} wasn''t installed, as Windows wasn''t given permission. If you can''t give it, someone with an administrator account on this PC can.'
  else if Code = 1618 then
    Why := 'Windows is busy installing something else, so Microsoft''s {#DotNet} couldn''t be. Wait a few minutes, then press Install again.'
  else if not Ran then
    Why := 'Microsoft''s {#DotNet} couldn''t be installed: ' + SysErrorMessage(Code)
  else if Why = '' then begin
    if Code = 0 then Why := 'Microsoft''s setup finished, but its {#DotNet} still isn''t in ' + DotNetFolder + ', where StormKeeper would look for it.'
    else Why := 'Microsoft''s {#DotNet} couldn''t be installed: its setup stopped with error ' + IntToStr(Code) + '.';
  end;
  SayNoDotNet(Why);
end;

// Looked at again each time: it may have been put on by hand while Setup was open.
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if ((CurPageID <> wpSelectTasks) and (CurPageID <> wpReady)) or HasDotNet then Exit;
  if not WizardIsTaskSelected('dotnet') then begin
    SayNoDotNet('Microsoft''s {#DotNet} isn''t on this PC, and isn''t ticked to be installed.');
    Result := False;
  end else if CurPageID = wpReady then
    Result := GetDotNet and InstallDotNet;
end;

function NeedRestart: Boolean;
begin
  Result := RestartWanted;
end;

// An update shows what's chosen now: it may have been changed in the app since the last setup.
procedure CurPageChanged(CurPageID: Integer);
begin
  // (a restart .NET wants isn't one to make by just pressing Finish: Plex may be busy)
  if (CurPageID = wpFinished) and RestartWanted then WizardForm.NoRadio.Checked := True;
  if (CurPageID <> wpSelectTasks) or TasksSeen then Exit;
  TasksSeen := True;
  if not Updating then Exit;
  // (Setup ticks what was ticked last time, and this wasn't there to be)
  if NeedsDotNet then WizardSelectTasks('dotnet');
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
    RegWriteStringValue(HKCU, RunKey, '{#RunValue}', ExpandConstant('"{app}\StormKeeper.exe" --hidden'))
  else
    RegDeleteValue(HKCU, RunKey, '{#RunValue}');
  RegDeleteValue(HKCU, RunKey, '{#OldRunValue}');
  RegDeleteValue(HKCU, RunKey, '{#OlderRunValue}');
end;

// Empty once StormKeeper isn't running; else why it still is.
function CloseRunning(Exe: String): String;
var
  Code: Integer;
begin
  Result := '';
  if not CheckForMutexes('{#RunningMutex}') then Exit;
  if not Exec(Exe, '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code) then Code := 3;
  Log('StormKeeper --quit: ' + IntToStr(Code));
  if Code = 0 then WasClosed := True
  else if Code = 2 then
    Result := 'StormKeeper is busy: a backup, restore or clean-up is running, or one of its windows is waiting for an answer. It''s been left running.' + #13#10#13#10 + 'Try again when it''s finished.'
  else if CheckForMutexes('{#RunningMutex}') then
    Result := 'StormKeeper is running, and this older version can''t be closed from here. Right-click its icon in the system tray, choose Quit, then try again.';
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
  if NeedsDotNet then Result := 'Microsoft''s {#DotNet} isn''t on this PC, and StormKeeper can''t start without it. Nothing has been changed.';
  if (Result <> '') or not CheckForMutexes('{#RunningMutex}') then Exit;
  ExtractTemporaryFile('StormKeeper.exe');
  Result := CloseOrAsk(ExpandConstant('{tmp}\StormKeeper.exe'), WizardSilent);
end;

// It was running before, so it is again, whether or not the window's wanted (and if Setup was stopped part way).
procedure DeinitializeSetup;
var
  Code: Integer;
  Exe: String;
begin
  if not WasClosed then Exit;
  Exe := ExpandConstant('{app}\StormKeeper.exe');
  if not FileExists(Exe) then Exe := ExpandConstant('{app}\PlexServerExtension.exe');
  if not FileExists(Exe) then Exe := ExpandConstant('{app}\PlexBackup.exe');
  if FileExists(Exe) and not CheckForMutexes('{#RunningMutex}') then Exec(Exe, '--hidden', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

function InitializeUninstall: Boolean;
begin
  Result := CloseOrAsk(ExpandConstant('{app}\StormKeeper.exe'), UninstallSilent) = '';
end;
