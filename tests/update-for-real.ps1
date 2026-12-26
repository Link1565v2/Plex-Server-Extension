# Carries out real updates between test builds, start to finish: the app looks, downloads, closes, the setup runs silently, and the
# new version comes up in the tray. All apart from an installed copy: its own AppId, folder, settings, Start With Windows
# entry and running mark, a stand-in feed on this PC, a key made for it, and no windows, tray icon or shortcuts.
#   pwsh tests\update-for-real.ps1 -Work <a new, empty folder>        (about 2 minutes; needs dist\matching, from publish.ps1)
param([Parameter(Mandatory)][string]$Work)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if ((Test-Path $Work) -and (Get-ChildItem $Work -Force)) { throw 'Give a new, empty folder' }
$Work = (New-Item -ItemType Directory -Force $Work).FullName
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
$guid = [guid]::NewGuid().ToString().ToUpper()
$run = 'StormKeeper Update Test'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstall = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{$guid}_is1"
$app = "$Work\app"; $data = "$Work\data"; $exe = "$app\StormKeeper.exe"; $u = "$data\updates"
$script:bad = 0
function Check($what, $ok, $more = '') { Write-Host "$(if ($ok) { '  ok  ' } else { ' FAIL ' }) $what$(if (-not $ok) { "  -> $more" })"; if (-not $ok) { $script:bad++ } }
function Until($seconds, $what) { $t = (Get-Date).AddSeconds($seconds); while ((Get-Date) -lt $t) { try { if (& $what) { return $true } } catch { }; Start-Sleep -Milliseconds 500 }; $false }
function Mine { @(Get-Process StormKeeper, StormKeeperUpdater -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Work\*" }) }
function Version { (Get-Item $exe).VersionInfo.ProductVersion -replace '\+.*' }
function Run-It($file, $what) { $p = Start-Process $file $what -PassThru; if (-not $p.WaitForExit(300000)) { throw "$file is still going" }; $p.ExitCode }
function State { Get-Content "$data\updates.json" -Raw | ConvertFrom-Json }
function Look-Again { $s = State; $s.Failed = ''; $s.LastLook = '0001-01-01T00:00:00'; $s | ConvertTo-Json -Depth 9 | Set-Content "$data\updates.json" }
function Close-It { Check 'it closes when asked' ((Run-It $exe '--quit') -eq 0); [void](Until 10 { -not (Mine) }) }
function Settled { Until 150 { -not (Test-Path "$u\result.json") -and -not (Get-Process StormKeeperUpdater -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Work\*" }) -and (Mine).Count -eq 1 } }

# ---- four versions: one to start from, a good one, one that won't start, and one for a .NET this PC hasn't got
$stock = "$Work\build"
New-Item -ItemType Directory "$stock\dist", "$Work\feed", $data | Out-Null
Copy-Item "$root\src" "$stock\src" -Recurse -Exclude bin, obj
Copy-Item "$root\setup.iss" $stock
New-Item -ItemType Directory "$stock\tools" | Out-Null; Copy-Item "$root\tools\dotnet.iss" "$stock\tools"
Copy-Item "$root\dist\matching" "$stock\dist\matching" -Recurse
New-Item -ItemType Directory "$stock\dist\ffmpeg" | Out-Null
'the same in all' | Set-Content "$stock\dist\ffmpeg\ffprobe.exe"        # (stand-ins: only where they end up matters here)
$public = & "$root\tools\make_release_key.ps1" -To "$Work\key.pem" 6>$null | Select-Object -Last 1
$built = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
foreach ($v in '90.0.1', '90.0.2', '90.0.3', '90.0.4') {
    $built++
    dotnet publish "$stock\src\PlexBackup.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none "-p:Version=$v" "-p:BuiltAt=$built" -o "$stock\dist" --nologo -v q
    if ($LASTEXITCODE) { throw 'The build failed' }
    "from $v" | Set-Content "$stock\dist\ffmpeg\ffmpeg.exe"
    if ($v -eq '90.0.3') { Copy-Item "$env:SystemRoot\System32\where.exe" "$stock\dist\StormKeeper.exe" }     # (closes at once)
    if ($v -eq '90.0.4') { (Get-Content "$stock\tools\dotnet.iss") -replace '(DotNetMajor )"\d+"', '$1"99"' | Set-Content "$stock\tools\dotnet.iss" }
    New-Item -ItemType Directory "$Work\feed\$v" | Out-Null
    & $iscc /Q "/DAppVersion=$v" "/DId={{$guid}" "/DIdKey={$guid}" "/DRunValue=$run" "/DOldRunValue=$run Old" "/DOlderRunValue=$run Older" '/DRunningMutex=PlexBackupTestRunning' "/O$Work\feed\$v" "$stock\setup.iss"
    if ($LASTEXITCODE) { throw 'The installer failed' }
    & "$root\tools\sign_release.ps1" -Setup "$Work\feed\$v\StormKeeperSetup.exe" -Version $v -Built $built -Notes "- New in $v" -Key "$Work\key.pem" -Public $public -Out "$Work\feed\$v"
}

# ---- the stand-in feed: whatever versions are named in on.txt
$port = Get-Random -Minimum 20000 -Maximum 40000
$feed = Start-Job -ArgumentList "$Work\feed", $port {
    param($dir, $port)
    $l = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $port); $l.Start()
    while ($true) {
        while (-not $l.Pending()) { Start-Sleep -Milliseconds 50 }      # (so it can be stopped)
        $c = $l.AcceptTcpClient()
        try {
            $s = $c.GetStream(); $q = [IO.StreamReader]::new($s); $path = $q.ReadLine().Split(' ')[1]; while ($q.ReadLine()) { }
            if ($path -eq '/releases') {
                $all = @(Get-Content "$dir\on.txt" | Where-Object { $_ } | ForEach-Object { $v = $_; @{ tag_name = "v$v"; draft = $false; prerelease = $false; assets = @(Get-ChildItem "$dir\$v" | ForEach-Object { @{ name = $_.Name; size = $_.Length; browser_download_url = "http://127.0.0.1:$port/$v/$($_.Name)" } }) } })
                $b = [Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $all -Depth 5))
            } else { $b = [IO.File]::ReadAllBytes("$dir$($path -replace '/', '\')") }
            $h = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nContent-Length: $($b.Length)`r`nConnection: close`r`n`r`n")
            $s.Write($h, 0, $h.Length); $s.Write($b, 0, $b.Length); $s.Flush()
        } catch { } finally { $c.Dispose() }
    }
}

$names = @{ DATA = $data; PLEX_DATA = "$Work\plex"; PLEX_EXE = "$Work\plex\none.exe"; PLEX_URL = 'http://127.0.0.1:1'; PLEX_KEY = 'Software\PlexBackupUpdateTest\Plex'; PLEX_SQLITE = "$Work\plex\none.exe"
    STORMAMP_KEY = 'Software\PlexBackupUpdateTest\StormAmp'; STORMAMP_FOLDER = 'none'; RUN_VALUE = $run; ICON = 'none'; UPDATE_FEED = "http://127.0.0.1:$port/releases"; UPDATE_KEY = $public; UPDATE_WAIT = '1'; UPDATE_QUIET = '1' }
try {
    foreach ($n in $names.Keys) { Set-Item "env:PLEXBACKUP_$n" $names[$n] }
    $off = @{ Repeat = 'Off' }
    @{ Folder = "$Work\backups"; Full = $off; Database = $off; Playlists = $off; KeepFull = 7 } | ConvertTo-Json | Set-Content "$data\settings.json"
    @{ Mode = 'Auto' } | ConvertTo-Json | Set-Content "$data\updates.json"
    $settings = (Get-FileHash "$data\settings.json").Hash

    Write-Host 'Installing 90.0.1'
    Check 'the first one installs' ((Run-It "$Work\feed\90.0.1\StormKeeperSetup.exe" "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=`"startup`" /DIR=`"$app`"") -eq 0)
    $start = (Get-ItemProperty $runKey).$run
    'someone else''s' | Set-Content "$app\other.txt"; 'theirs' | Set-Content "$app\ffmpeg\other.txt"
    function FFmpeg { Get-Content "$app\ffmpeg\ffmpeg.exe" }
    Check 'ffmpeg comes with it' ((FFmpeg) -eq 'from 90.0.1' -and (Test-Path "$app\ffmpeg\ffprobe.exe"))

    Write-Host 'An ordinary update, by itself'
    '90.0.2' | Set-Content "$Work\feed\on.txt"
    Start-Process $exe '--hidden'
    Check 'it updates itself' ((Until 180 { (State).Last }) -and (State).Last.Ok -and (Version) -eq '90.0.2') "$(try { (State).Last.Message } catch { })"
    [void](Settled)
    Check 'the new version is running, with no window' ((Mine).Count -eq 1 -and (Mine)[0].MainWindowHandle -eq 0)
    Check 'the settings and Start With Windows are as they were' ((Get-FileHash "$data\settings.json").Hash -eq $settings -and $start -and (Get-ItemProperty $runKey).$run -eq $start)
    Check 'nothing else in its folder is touched' ((Test-Path "$app\other.txt") -and (Get-Content "$app\ffmpeg\other.txt") -eq 'theirs')
    Check 'ffmpeg is updated, and only the part that changed is kept' ((FFmpeg) -eq 'from 90.0.2' -and (Get-ChildItem "$u\previous\ffmpeg" -File).Name -eq 'ffmpeg.exe' -and (Get-Content "$u\previous\ffmpeg\ffmpeg.exe") -eq 'from 90.0.1')
    Check 'Windows'' list says the new version' ((Get-ItemProperty $uninstall).DisplayVersion -eq '90.0.2')
    Check 'the version before is kept, and the setup is cleared away' ((Get-Content "$u\previous\version.txt") -eq '90.0.1' -and -not (Test-Path "$u\*Setup-*"))
    $old = @(Get-ChildItem "$u\previous\matching" -Recurse -File).Count

    Write-Host 'An update that isn''t the project''s, handed straight to the updater'
    Close-It
    '' | Set-Content "$Work\feed\on.txt"
    # (the last one's file can be held for a moment after it's ended: a few tries)
    function Updater($job) { if (-not (Until 10 { Copy-Item $exe "$u\StormKeeperUpdater.exe" -Force -ErrorAction Stop; $true })) { throw 'The updater can''t be replaced' }; $job | ConvertTo-Json | Set-Content "$u\job.json"; $n = Run-It "$u\StormKeeperUpdater.exe" '--apply-update'; [void](Settled); $n }
    Copy-Item "$Work\feed\90.0.3\StormKeeperSetup.exe" "$u\StormKeeperSetup-90.0.3.exe"
    $list = [IO.File]::ReadAllBytes("$Work\feed\90.0.3\release.json"); $sig = Get-Content "$Work\feed\90.0.2\release.json.sig"
    $n = Updater @{ Version = '90.0.3'; From = '90.0.2'; App = $app; List = [Convert]::ToBase64String($list); Signature = $sig }
    Check 'a wrong signature is refused, and the app is opened again as it was' ($n -eq 1 -and (Version) -eq '90.0.2' -and (Mine).Count -eq 1) "$n $(Version)"
    Close-It
    Add-Content "$u\StormKeeperSetup-90.0.3.exe" 'x'
    $n = Updater @{ Version = '90.0.3'; From = '90.0.2'; App = $app; List = [Convert]::ToBase64String($list); Signature = (Get-Content "$Work\feed\90.0.3\release.json.sig") }
    Check 'so is a setup that isn''t the one signed' ($n -eq 1 -and (Version) -eq '90.0.2' -and (Mine).Count -eq 1) "$n $(Version)"
    $n = Updater @{ Version = '90.0.3'; From = '90.0.2'; App = $app; List = ''; Signature = '' }
    Check 'nothing''s done while the app is still open' ($n -eq 1 -and (Version) -eq '90.0.2' -and (Mine).Count -eq 1) "$n $(Version)"

    Write-Host 'Going back'
    Close-It
    $n = Updater @{ RollBack = $true; Version = '90.0.1'; From = '90.0.2'; App = $app }
    Check 'it goes back to the version before' ($n -eq 0 -and (Version) -eq '90.0.1' -and (Mine).Count -eq 1 -and (Get-ItemProperty $uninstall).DisplayVersion -eq '90.0.1') "$n $(Version)"
    Check '...with all its files' (@(Get-ChildItem "$app\matching" -Recurse -File).Count -eq $old -and -not (Test-Path "$u\previous"))
    Check '...and its ffmpeg' ((FFmpeg) -eq 'from 90.0.1' -and (Get-Content "$app\ffmpeg\ffprobe.exe") -eq 'the same in all')

    Write-Host 'A version that won''t start'
    Close-It
    '90.0.3' | Set-Content "$Work\feed\on.txt"
    Look-Again
    Start-Process $exe '--hidden'
    Check 'it''s tried, and the one before is put back' ((Until 240 { (State).Failed -eq '90.0.3' }) -and (Version) -eq '90.0.1') "$(Version)"
    [void](Settled)
    Check '...which is running, and says so' ((Mine).Count -eq 1 -and -not (State).Last.Ok -and (State).Last.Message -like '*still on 90.0.1*') "$((State).Last.Message)"
    Write-Host "       `"$((State).Last.Message)`""
    Check '...with its own ffmpeg' ((FFmpeg) -eq 'from 90.0.1' -and (Test-Path "$app\ffmpeg\ffprobe.exe"))
    Check '...and in Windows'' list' ((Get-ItemProperty $uninstall).DisplayVersion -eq '90.0.1')

    Write-Host 'A version that needs a .NET this PC hasn''t got'
    Close-It
    '90.0.4' | Set-Content "$Work\feed\on.txt"
    Look-Again
    Start-Process $exe '--hidden'
    Check 'it''s refused with nothing asked, and the one there runs again' ((Until 180 { (State).Failed -eq '90.0.4' }) -and (Settled) -and (Version) -eq '90.0.1' -and (Get-ItemProperty $uninstall).DisplayVersion -eq '90.0.1') "$(Version)"
    Check '...and says what''s needed' ((State).Last.Message -like '*needs Microsoft''s .NET 99 Desktop Runtime (x64)*still on 90.0.1*') "$((State).Last.Message)"
    Write-Host "       `"$((State).Last.Message)`""
    Start-Sleep 12
    Check 'Automatic doesn''t try that one again' ((Version) -eq '90.0.1' -and (Mine).Count -eq 1 -and (Get-ItemProperty $runKey).$run -eq $start -and (Get-FileHash "$data\settings.json").Hash -eq $settings)
}
finally {
    # (everything that was put on the PC goes again)
    if (Test-Path $exe) { try { [void](Run-It $exe '--quit') } catch { } }
    Mine | Stop-Process -Force -ErrorAction SilentlyContinue
    if (Test-Path "$app\unins000.exe") { [void](Run-It "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART') }
    Remove-ItemProperty $runKey $run -ErrorAction SilentlyContinue
    Remove-Item $uninstall, 'HKCU:\Software\PlexBackupUpdateTest' -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($n in $names.Keys) { Remove-Item "env:PLEXBACKUP_$n" -ErrorAction SilentlyContinue }
    $feed | Stop-Job -PassThru | Remove-Job
    Remove-Item "$Work\key.pem" -ErrorAction SilentlyContinue
}
Write-Host $(if ($script:bad) { "$($script:bad) FAILED (what happened is in $u\update.log)" } else { 'All passed' })
exit [int][bool]$script:bad
