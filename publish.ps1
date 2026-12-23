# Builds dist\ (PlexServerExtension.exe and its matching folder; needs the .NET 10 Desktop Runtime) and, with Inno Setup 6,
# dist\PlexServerExtensionSetup.exe. Restoring playlists uses StormAmp's own matcher.py, textsearch.py and parsers.py as last
# committed there, and the small Python its installer uses, so both come from a StormAmp checkout: -StormAmp <folder>, or
# the folder named in stormamp-checkout.txt beside this script (not in git), or ..\StormAmp.
# -Beta makes the release a pre-release: only copies set to Beta take it.
param([string]$StormAmp, [switch]$NoRelease, [switch]$Beta)
$ErrorActionPreference = 'Stop'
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

$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
if (Test-Path $iscc) { 
    # (antivirus can hold the new file for a moment, which fails it: so a few tries)
    foreach ($try in 1..5) { & $iscc /Q "/DAppVersion=$v" "$PSScriptRoot\setup.iss"; if (-not $LASTEXITCODE) { break }; Start-Sleep 3 }
    if ($LASTEXITCODE) { throw 'The installer failed' }
    Set-Content "$PSScriptRoot\dist\built-from.txt" $from, $built
}
Get-ChildItem "$PSScriptRoot\dist" | Format-Table Name, Length

# A new version goes on GitHub as a release by itself (tools\release.ps1: once per version, committed work only).
if (-not $NoRelease) { & "$PSScriptRoot\tools\release.ps1" -Beta:$Beta }
