; StormKeeper's installer, built by publish.ps1. For this Windows user only, no admin; the person picks the folder.
; Uninstalling leaves the backups, and the settings in %LOCALAPPDATA%\Plex Backup.
; It was called Plex Backup until 1.6.0, then Plex Server Extension until 1.13.0. The same Id, so this updates those: their
; program files and shortcuts go, and their Start With Windows entry is carried over.
; Setup closes a StormKeeper that's running by itself (StormKeeper.exe --quit), once Install is pressed, and opens it again
; afterwards. One that's busy is never closed: Setup says so and offers to try again (a silent one stops).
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
; (for the zip ffmpeg comes in)
ArchiveExtraction=full

[Tasks]
Name: startmenu; Description: "Put StormKeeper in the Start menu"
Name: desktopicon; Description: "Put StormKeeper on the desktop"; Flags: unchecked

Name: "startup"; Description: "Start StormKeeper with Windows (in the tray)"

; Only offered when no ffmpeg is found already. A Windows build from gyan.dev, checked against the hash it publishes.
Name: "ffmpeg"; Description: "Download ffmpeg, for Stereo Sound (about 115 MB, from gyan.dev)"; Check: NoFFmpeg

[Files]
Source: "dist\StormKeeper.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "dist\matching\*"; DestDir: "{app}\matching"; Flags: ignoreversion recursesubdirs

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

  FFmpegZip = 'https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip';

var
  WasClosed, Updating, TasksSeen: Boolean;

// No ffmpeg (with ffprobe) where the app would find one: its own folder, PATH, or winget's.
function NoFFmpeg: Boolean;
var
  F: TFindRec;
begin
  Result := True;
#ifdef OfferFFmpeg
  Exit;  // (a test build: offered even where ffmpeg's found)
#endif
  Result := False;
  if FileExists(ExpandConstant('{app}\ffmpeg\ffprobe.exe')) or FileExists(ExpandConstant('{app}\ffprobe.exe')) then Exit;
  if (FileSearch('ffmpeg.exe', GetEnv('PATH')) <> '') and (FileSearch('ffprobe.exe', GetEnv('PATH')) <> '') then Exit;
  if FindFirst(ExpandConstant('{localappdata}\Microsoft\WinGet\Packages\*FFmpeg*'), F) then begin FindClose(F); Exit; end;
  Result := True;
end;

function OnDownload(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if ProgressMax > 0 then
  begin
    WizardForm.StatusLabel.Caption := Format('Downloading ffmpeg: %d of %d MB', [Integer(Progress div 1048576), Integer(ProgressMax div 1048576)]);
    WizardForm.ProgressGauge.Position := Integer(Progress * WizardForm.ProgressGauge.Max div ProgressMax);
  end;
  Result := True;
end;

// Into {app}\ffmpeg: ffmpeg.exe, ffprobe.exe and its licence. If it can't be had, the app is installed anyway, and says so.
procedure GetFFmpeg;
var
  Sha, Tmp, Bin: String;
  Got: AnsiString;
  F: TFindRec;
begin
  Tmp := ExpandConstant('{tmp}');
  try
    WizardForm.StatusLabel.Caption := 'Downloading ffmpeg…';
    DownloadTemporaryFile(FFmpegZip + '.sha256', 'ffmpeg.sha256', '', @OnDownload);
    if not LoadStringFromFile(Tmp + '\ffmpeg.sha256', Got) then RaiseException('its hash couldn''t be read');
    Sha := Lowercase(Copy(Trim(String(Got)), 1, 64));
    if Length(Sha) <> 64 then RaiseException('its hash isn''t one');
    DownloadTemporaryFile(FFmpegZip, 'ffmpeg.zip', Sha, @OnDownload);
    WizardForm.StatusLabel.Caption := 'Unpacking ffmpeg…';
    ExtractArchive(Tmp + '\ffmpeg.zip', Tmp + '\ffmpeg', '', True, nil);
    Bin := '';
    if FindFirst(Tmp + '\ffmpeg\*', F) then
    try
      repeat
        if (F.Name <> '.') and (F.Name <> '..') and FileExists(Tmp + '\ffmpeg\' + F.Name + '\bin\ffprobe.exe') then Bin := Tmp + '\ffmpeg\' + F.Name;
      until (Bin <> '') or not FindNext(F);
    finally
      FindClose(F);
    end;
    if Bin = '' then RaiseException('ffmpeg.exe isn''t in what was downloaded');
    ForceDirectories(ExpandConstant('{app}\ffmpeg'));
    if not (FileCopy(Bin + '\bin\ffmpeg.exe', ExpandConstant('{app}\ffmpeg\ffmpeg.exe'), False)
        and FileCopy(Bin + '\bin\ffprobe.exe', ExpandConstant('{app}\ffmpeg\ffprobe.exe'), False)) then RaiseException('it couldn''t be put in the app''s folder');
    FileCopy(Bin + '\LICENSE', ExpandConstant('{app}\ffmpeg\LICENSE.txt'), False);
    Log('ffmpeg downloaded');
  except
    Log('ffmpeg: ' + GetExceptionMessage);
    if not WizardSilent then
      MsgBox('ffmpeg couldn''t be downloaded (' + GetExceptionMessage + ').' + #13#10#13#10 +
        'StormKeeper is installed. For Stereo Sound, run this setup again later, or install ffmpeg and choose its folder on the Stereo Sound page.', mbInformation, MB_OK);
  end;
end;

function StartsNow: Boolean;
begin
  Result := RegValueExists(HKCU, RunKey, '{#RunValue}') or RegValueExists(HKCU, RunKey, '{#OldRunValue}') or RegValueExists(HKCU, RunKey, '{#OlderRunValue}');
end;

// The .NET 10 Desktop Runtime (x64), where .NET's own setup says it is, or where it always goes.
function HasDotNet: Boolean;
var
  Dir: String;
  F: TFindRec;
begin
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Dir) then Dir := ExpandConstant('{commonpf64}\dotnet');
  Result := FindFirst(AddBackslash(Dir) + 'shared\Microsoft.WindowsDesktop.App\10.0.*', F);
  if Result then FindClose(F);
end;

// Looked for before anything's changed: without it the new version can't start, and an update would leave no backups running.
function InitializeSetup: Boolean;
var
  Code: Integer;
begin
  Updating := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#IdKey}_is1');
  Result := HasDotNet;
  if Result then Exit;
  Log('The .NET 10 Desktop Runtime (x64) isn''t installed, so nothing was changed');
  if WizardSilent then Exit;
  if MsgBox('StormKeeper needs the .NET 10 Desktop Runtime (x64) from Microsoft, and it isn''t on this PC. Nothing has been changed.' + #13#10#13#10 +
    'Open the page to download it? Run this setup again once it''s installed.', mbConfirmation, MB_YESNO) = IDYES then
    ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/10.0', '', '', SW_SHOWNORMAL, ewNoWait, Code);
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
  if WizardIsTaskSelected('ffmpeg') then GetFFmpeg;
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
  if not CheckForMutexes('{#RunningMutex}') then Exit;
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
