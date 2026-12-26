# Puts dist\StormKeeperSetup.exe on GitHub as a release, once per version: run by publish.ps1 after a build, or alone.
# Only a version that has no release yet, and only from committed work: main is pushed first, so the release's tag is the
# code the setup was built from. -DryRun says what would happen and shows the notes, and changes nothing.
# Uses the GitHub sign-in Git already keeps for pushing (it never prints it).
# -Source only prints a hash of the code a setup is built from (publish.ps1 writes it to dist\built-from.txt beside the
# setup it makes), so a setup built from older code is never released as this version.
# The release carries release.json (version, size, SHA-256, what's new, when it was built) and release.json.sig, its signature
# by the project's own key (-Key; private\release-signing, never in git): the app only takes an update that has them.
# The source of the ffmpeg in the setup goes on every release beside it, as its licence asks (tools\ffmpeg_source.ps1 makes it).
# The two Linux downloads (tools\linux_package.ps1) go on it too, built from the code as it is now, with the .NET the setup has.
# Their SHA-256 are in the notes, not in release.json: the Linux version doesn't update itself. -LinuxSource prints a hash of their code.
# -Beta makes it a pre-release: only copies set to Beta take it.
param([switch]$DryRun, [switch]$Source, [switch]$LinuxSource, [switch]$Beta, [string]$Key)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$setup = "$root\dist\StormKeeperSetup.exe"
$v = ([xml](Get-Content "$root\src\PlexBackup.csproj")).Project.PropertyGroup.Version
$tag = "v$v"

function Skip($why) { Write-Host "No GitHub release: $why"; exit 0 }
function Invoke-Git { $ErrorActionPreference = 'Continue'; $o = & git -C $root @args 2>&1; if ($LASTEXITCODE) { throw "git $args failed: $o" }; $o }

function Get-Source($of) {
    $files = @(Invoke-Git ls-files --cached --others --exclude-standard -- @of) | Where-Object { $_ -and (Test-Path (Join-Path $root $_)) } | Sort-Object
    $all = foreach ($f in $files) { "$f " + (Get-FileHash -LiteralPath (Join-Path $root $f) -Algorithm SHA256).Hash }
    (Get-FileHash -InputStream ([IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($all -join "`n"))) -Algorithm SHA256).Hash
}
$ofSetup = 'src', 'matching', 'setup.iss', 'tools/ffmpeg.json', 'tools/dotnet.iss'
$ofLinux = 'src', 'linux', 'branding/stormkeeper-mark.svg', 'LICENSE', 'tools/linux_package.ps1'
if ($Source) { Get-Source $ofSetup; exit 0 }
if ($LinuxSource) { Get-Source $ofLinux; exit 0 }

if (-not (Test-Path $setup)) { Skip "there's no setup in dist (Inno Setup missing?)" }
$set = (Get-Item $setup).VersionInfo.ProductVersion.Trim()
if ($set -ne $v) { Skip "the setup in dist is $set, not $v" }
$stamp = "$root\dist\built-from.txt"
if (-not (Test-Path $stamp) -or (Get-Content $stamp -TotalCount 1).Trim() -ne (Get-Source $ofSetup)) { Skip "the setup in dist wasn't built from the code as it is now (run publish.ps1 again)" }
if (-not $Key) { $Key = "$root\private\release-signing\plex-server-extension-release-key.pem" }
if (-not (Test-Path $Key)) { Skip "the signing key isn't at $Key (copy it back from your backup). A release without it would never be taken by the app" }
$built = Get-Content $stamp | Select-Object -Index 1
if ($built -notmatch '^\d{10}$') { Skip "dist\built-from.txt doesn't say when the setup was built (run publish.ps1 again)" }
$ff = Get-Content "$root\tools\ffmpeg.json" -Raw | ConvertFrom-Json
$source_ = "$root\dist\ffmpeg-$($ff.version)-source.zip"
& "$PSScriptRoot\ffmpeg_source.ps1" -Check
if ($LASTEXITCODE) { Skip "the source of the ffmpeg in the setup isn't in dist, or isn't all there (run tools\ffmpeg_source.ps1). Its licence asks for it beside the setup" }
$linux = 'StormKeeper-linux-x64.tar.gz', 'StormKeeper-linux-arm64.tar.gz'
$its = @(if (Test-Path "$root\dist\linux-built-from.txt") { Get-Content "$root\dist\linux-built-from.txt" })
if ($its.Count -lt 5 -or $its[0] -ne (Get-Source $ofLinux)) { Skip "the Linux downloads aren't in dist, or weren't built from the code as it is now (run tools\linux_package.ps1)" }
if ($its[1] -ne $v) { Skip "the Linux downloads are $($its[1]), not $v (the version is in linux\StormKeeper.Linux.csproj too)" }
$net = (Select-String -Path "$root\tools\dotnet.iss" -Pattern '^#define DotNetVersion "(.*)"$').Matches[0].Groups[1].Value
if ($its[2] -ne $net) { Skip "the Linux downloads have .NET $($its[2]) in them, and the setup's is ${net}: install the .NET SDK that comes with $net, then run tools\linux_package.ps1" }
$hashes = @{}
foreach ($f in $linux) {
    if (-not (Test-Path "$root\dist\$f")) { Skip "$f isn't in dist (run tools\linux_package.ps1)" }
    $hashes[$f] = (Get-FileHash "$root\dist\$f" -Algorithm SHA256).Hash
    if ("$($hashes[$f]) $f" -notin $its) { Skip "$f isn't as it was made (run tools\linux_package.ps1)" }
}
$url = (& git -C $root remote get-url origin 2>$null)
if ($LASTEXITCODE -or $url -notmatch 'github\.com[/:]([^/]+)/([^/.]+?)(\.git)?$') { Skip 'this folder has no GitHub remote' }
$repo = "$($Matches[1])/$($Matches[2])"

$cred = "protocol=https`nhost=github.com`n`n" | git credential fill 2>$null
$token = ($cred | Where-Object { $_ -like 'password=*' }) -replace '^password=', ''
if (-not $token) { Skip "Git has no GitHub sign-in saved" }
$h = @{ Authorization = "Bearer $token"; Accept = 'application/vnd.github+json'; 'X-GitHub-Api-Version' = '2022-11-28' }
$api = "https://api.github.com/repos/$repo"

try { Invoke-RestMethod "$api/releases/tags/$tag" -Headers $h | Out-Null; Skip "$tag is already released" }
catch { if ($_.Exception.Response.StatusCode.value__ -ne 404) { throw } }

if (Invoke-Git status --porcelain) { Skip "there are changes not committed yet (commit them, then run tools\release.ps1)" }
if ((Invoke-Git branch --show-current) -ne 'main') { Skip "this isn't the main branch" }

# The notes: what's changed since the last release, from the commit messages, then how to install.
Invoke-Git fetch -q --tags origin | Out-Null
$last = & git -C $root describe --tags --abbrev=0 --match 'v*' 2>$null
$range = if ($LASTEXITCODE) { 'HEAD' } else { "$last..HEAD" }
$changes = @(Invoke-Git log --no-merges --format=%s $range) | Where-Object { $_ } | ForEach-Object { "- $_" }
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash
$notes = @"
### Changes$(if ($last) { " since $last" })
$($changes -join "`n")

### Install on Windows
Download **StormKeeperSetup.exe** and run it. It installs for the current user (no admin needed for StormKeeper itself) and updates an installed copy in place, keeping its settings. It needs Microsoft's [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64): if that's missing, the setup offers to download and install it, and Windows asks for permission. [FFmpeg](https://ffmpeg.org) $($ff.version), for Stereo Sound, is inside.

SHA-256: ``$hash``

### Install on Linux
**StormKeeper is developed for Windows first, and the Linux version has only been tested on Debian, and in Docker on Windows 11.** If anything goes wrong, please [report it](https://github.com/$repo/issues).

An early version, for a Plex that's installed on the machine (for one in Docker, see below): it makes backups and has Stereo Sound, but can't restore yet. For most processors, on the server:

``````
curl -LO https://github.com/$repo/releases/download/$tag/$($linux[0])
tar xzf $($linux[0])
sudo sh stormkeeper/install.sh
``````

For ARM64, it's **$($linux[1])**, which hasn't been tried on a real machine yet. To update, do the same again: settings and backups stay. The [Linux guide](https://github.com/$repo/blob/$tag/linux/README.md) has the rest.

SHA-256, x64: ``$($hashes[$linux[0]])``
SHA-256, ARM64: ``$($hashes[$linux[1]])``

### If Plex is in Docker, on Linux or Windows
Use the Docker version, and only then: with a Plex that's installed, use one of the above. The image is ``ghcr.io/$($repo.ToLower() -replace '/.*')/stormkeeper:$v``, there a few minutes after this release. How to set it up: [Plex in Docker](https://github.com/$repo/blob/$tag/linux/README.md#plex-in-docker), or [Docker Desktop on Windows](https://github.com/$repo/blob/$tag/linux/README.md#docker-desktop-on-windows).

### FFmpeg's source
The setup has ``ffmpeg.exe`` and ``ffprobe.exe`` in it: programs of their own, under the [GNU GPL, version 3](https://www.gnu.org/licenses/gpl-3.0.html). Their source, with that of the libraries in them, is **ffmpeg-$($ff.version)-source.zip** below. You don't need it to use StormKeeper.
"@

# Signed before anything's pushed, and checked with the key the app has: a wrong key stops it here.
& "$PSScriptRoot\sign_release.ps1" -Setup $setup -Version $v -Built $built -Notes ($changes -join "`n") -Beta:$Beta -Key $Key -Out "$root\dist"
$files = $setup, "$root\dist\release.json", "$root\dist\release.json.sig", $source_ + ($linux | ForEach-Object { "$root\dist\$_" })

if ($DryRun) { Write-Host "Would push main to $repo and release $tag with these files:`n$(($files | ForEach-Object { "  $(Split-Path $_ -Leaf), $([math]::Round((Get-Item $_).Length / 1MB, 1)) MB" }) -join "`n")`n`n$notes"; exit 0 }

# Made as a draft, and only shown to anyone once the setup and its signed list are on it.
Invoke-Git push -q origin main | Out-Null
$body = @{ tag_name = $tag; target_commitish = (Invoke-Git rev-parse HEAD); name = "StormKeeper $v"; body = $notes; draft = $true; prerelease = [bool]$Beta } | ConvertTo-Json
$rel = Invoke-RestMethod "$api/releases" -Method Post -Headers $h -Body $body -ContentType 'application/json'
try {
    foreach ($f in $files) {
        $n = Split-Path $f -Leaf
        $a = Invoke-RestMethod "https://uploads.github.com/repos/$repo/releases/$($rel.id)/assets?name=$n" -Method Post -Headers $h -InFile $f -ContentType 'application/octet-stream'
        if ($a.name -ne $n -or $a.size -ne (Get-Item $f).Length) { throw "$n went up as $($a.name), $($a.size) bytes, not $((Get-Item $f).Length)" }
    }
    $rel = Invoke-RestMethod "$api/releases/$($rel.id)" -Method Patch -Headers $h -Body (@{ draft = $false } | ConvertTo-Json) -ContentType 'application/json'
} catch {
    # A release with something missing is worse than none: take it away (and its tag) so the next run tries again.
    Invoke-RestMethod "$api/releases/$($rel.id)" -Method Delete -Headers $h | Out-Null
    Invoke-RestMethod "$api/git/refs/tags/$tag" -Method Delete -Headers $h -ErrorAction SilentlyContinue | Out-Null
    throw "The files couldn't be put on the release, so it was taken back: $_"
}
Invoke-Git fetch -q --tags origin | Out-Null
Write-Host "Released $tag`: $($rel.html_url)"
