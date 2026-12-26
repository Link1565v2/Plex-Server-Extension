# Builds dist\ (StormKeeper.exe and its matching folder; needs the .NET 10 Desktop Runtime, which the setup offers to install) and, with Inno Setup 6,
# dist\StormKeeperSetup.exe. Restoring playlists uses StormAmp's own matcher.py, textsearch.py and parsers.py as last
# committed there, and the small Python its installer uses, so both come from a StormAmp checkout: -StormAmp <folder>, or
# the folder named in stormamp-checkout.txt beside this script (not in git), or ..\StormAmp.
# ffmpeg and ffprobe go in the setup too: Gyan's build, the version and SHA-256 in tools\ffmpeg.json, kept in cache\.
# A release has the Linux downloads too (tools\linux_package.ps1), so they're made as well, but not with -NoRelease.
# -Beta makes the release a pre-release: only copies set to Beta take it.
param([string]$StormAmp, [switch]$NoRelease, [switch]$Beta)
$ErrorActionPreference = 'Stop'
# (the setup offers to install .NET where it's missing: a release has Microsoft's newest, with its security fixes)
if (-not $NoRelease) { & "$PSScriptRoot\tools\dotnet_runtime.ps1"; if ($LASTEXITCODE) { throw 'Not built: that comes first (or -NoRelease)' } }
if (-not $StormAmp -and (Test-Path "$PSScriptRoot\stormamp-checkout.txt")) { $StormAmp = (Get-Content "$PSScriptRoot\stormamp-checkout.txt" -TotalCount 1).Trim() }
if (-not $StormAmp) { $StormAmp = Join-Path (Split-Path $PSScriptRoot) 'StormAmp' }
if (-not (Test-Path "$StormAmp\matcher.py")) { throw "No StormAmp checkout at ${StormAmp}: give -StormAmp <folder>" }
$v = ([xml](Get-Content "$PSScriptRoot\src\PlexBackup.csproj")).Project.PropertyGroup.Version
# (what the code is now: written beside the setup once it's made, and checked before it's released)
$from = & "$PSScriptRoot\tools\release.ps1" -Source
# (when it was built is in the program and in the release's signed list, so a copy is never "updated" to an older build)
$built = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
Remove-Item "$PSScriptRoot\dist\built-from.txt" -ErrorAction SilentlyContinue
dotnet publish "$PSScriptRoot\src\PlexBackup.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none "-p:BuiltAt=$built" -o "$PSScriptRoot\dist" --nologo -v q
if ($LASTEXITCODE) { throw 'The build failed' }

$m = "$PSScriptRoot\dist\matching"
if (Test-Path $m) { Remove-Item $m -Recurse -Force }
New-Item -ItemType Directory $m | Out-Null
$zip = "$StormAmp\installer\cache\python-3.13.17-embed-amd64.zip"
if ((Get-FileHash $zip).Hash -ne '9e35319bffedab8b36ad44d8f377cb4f1733bcec257a0b6d04d94f01486ddb38') { throw "Not the Python expected: $zip" }
Expand-Archive $zip "$m\python"
$tmp = "$m\stormamp.zip"
git -C $StormAmp archive --format=zip -o $tmp HEAD matcher.py textsearch.py parsers.py LICENSE
if ($LASTEXITCODE) { throw "StormAmp's matcher couldn't be copied" }
Expand-Archive $tmp $m; Remove-Item $tmp; Rename-Item "$m\LICENSE" 'StormAmp LICENSE.txt'
Set-Content "$m\from.txt" "matcher.py, textsearch.py and parsers.py are StormAmp's, from its commit $(git -C $StormAmp rev-parse --short HEAD)"
Copy-Item "$PSScriptRoot\matching\match.py" $m
'{"do":"read","files":[]}' | & "$m\python\python.exe" -I -B "$m\match.py"
if ($LASTEXITCODE) { throw "The matcher doesn't run" }

# ffmpeg, for Stereo Sound, with its licence and where its source is.
$ff = Get-Content "$PSScriptRoot\tools\ffmpeg.json" -Raw | ConvertFrom-Json
$cache = "$PSScriptRoot\cache"; $zip = "$cache\$($ff.zip)"
New-Item -ItemType Directory -Force $cache | Out-Null
if (-not (Test-Path $zip)) {
    Write-Host "Downloading $($ff.zip)"
    $was = $ProgressPreference; $ProgressPreference = 'SilentlyContinue'      # (its progress bar makes it many times slower)
    Invoke-WebRequest $ff.url -OutFile "$zip.part" -UseBasicParsing
    $ProgressPreference = $was
    Move-Item "$zip.part" $zip -Force
}
if ((Get-FileHash $zip).Hash -ne $ff.sha256) { throw "Not the ffmpeg expected: $zip (delete it to download it again)" }
$to = "$PSScriptRoot\dist\ffmpeg"; $tmp = "$cache\unpacked"
foreach ($d in $to, $tmp) { if (Test-Path $d) { Remove-Item $d -Recurse -Force } }
New-Item -ItemType Directory $to | Out-Null
Expand-Archive $zip $tmp
$from_ = (Get-ChildItem $tmp -Directory | Select-Object -First 1).FullName
Copy-Item "$from_\bin\ffmpeg.exe", "$from_\bin\ffprobe.exe" $to
Copy-Item "$from_\LICENSE" "$to\LICENSE.txt"; Copy-Item "$from_\README.txt" "$to\README.txt"
Remove-Item $tmp -Recurse -Force
Set-Content "$to\SOURCE.txt" @"
FFmpeg $($ff.version) (ffmpeg.exe and ffprobe.exe), from https://ffmpeg.org, as built by Gyan Doshi (https://www.gyan.dev/ffmpeg/builds).
They are programs of their own, not part of StormKeeper, and under the GNU General Public License, version 3: see LICENSE.txt.
FFmpeg is a trademark of Fabrice Bellard.

Their source code, with that of the libraries in them, is ffmpeg-$($ff.version)-source.zip, free, beside the setup of the StormKeeper version
they came with: https://github.com/Link1565v2/StormKeeper-Public/releases
"@
foreach ($x in 'ffmpeg', 'ffprobe') { $said = & "$to\$x.exe" -hide_banner -version | Select-Object -First 1; if ($LASTEXITCODE -or $said -notlike "$x version $($ff.version)-*") { throw "$x doesn't run, or isn't $($ff.version): $said" } }

$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
if (Test-Path $iscc) { 
    # (antivirus can hold the new file for a moment, which fails it: so a few tries)
    foreach ($try in 1..5) { & $iscc /Q "/DAppVersion=$v" "$PSScriptRoot\setup.iss"; if (-not $LASTEXITCODE) { break }; Start-Sleep 3 }
    if ($LASTEXITCODE) { throw 'The installer failed' }
    Set-Content "$PSScriptRoot\dist\built-from.txt" $from, $built
}
Get-ChildItem "$PSScriptRoot\dist" | Format-Table Name, Length

# A new version goes on GitHub as a release by itself (tools\release.ps1: once per version, committed work only).
if (-not $NoRelease) { & "$PSScriptRoot\tools\linux_package.ps1"; & "$PSScriptRoot\tools\release.ps1" -Beta:$Beta }
