# Puts dist\PlexServerExtensionSetup.exe on GitHub as a release, once per version: run by publish.ps1 after a build, or alone.
# Only a version that has no release yet, and only from committed work: main is pushed first, so the release's tag is the
# code the setup was built from. -DryRun says what would happen and shows the notes, and changes nothing.
# Uses the GitHub sign-in Git already keeps for pushing (it never prints it).
# -Source only prints a hash of the code a setup is built from (publish.ps1 writes it to dist\built-from.txt beside the
# setup it makes), so a setup built from older code is never released as this version.
param([switch]$DryRun, [switch]$Source)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$setup = "$root\dist\PlexServerExtensionSetup.exe"
$v = ([xml](Get-Content "$root\src\PlexBackup.csproj")).Project.PropertyGroup.Version
$tag = "v$v"

function Skip($why) { Write-Host "No GitHub release: $why"; exit 0 }
function Invoke-Git { $ErrorActionPreference = 'Continue'; $o = & git -C $root @args 2>&1; if ($LASTEXITCODE) { throw "git $args failed: $o" }; $o }

function Get-Source {
    $files = @(Invoke-Git ls-files -- src matching setup.iss) | Where-Object { $_ -and (Test-Path (Join-Path $root $_)) } | Sort-Object
    $all = foreach ($f in $files) { "$f " + (Get-FileHash -LiteralPath (Join-Path $root $f) -Algorithm SHA256).Hash }
    (Get-FileHash -InputStream ([IO.MemoryStream]::new([Text.Encoding]::UTF8.GetBytes($all -join "`n"))) -Algorithm SHA256).Hash
}
if ($Source) { Get-Source; exit 0 }

if (-not (Test-Path $setup)) { Skip "there's no setup in dist (Inno Setup missing?)" }
$set = (Get-Item $setup).VersionInfo.ProductVersion.Trim()
if ($set -ne $v) { Skip "the setup in dist is $set, not $v" }
$stamp = "$root\dist\built-from.txt"
if (-not (Test-Path $stamp) -or (Get-Content $stamp -TotalCount 1).Trim() -ne (Get-Source)) { Skip "the setup in dist wasn't built from the code as it is now (run publish.ps1 again)" }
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

### Install
Download **PlexServerExtensionSetup.exe** and run it. It installs for the current user (no admin needed) and updates an installed copy in place, keeping its settings. It needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64). Stereo Sound needs [ffmpeg](https://ffmpeg.org): tick Download ffmpeg in the setup, or use one that's installed already.

SHA-256: ``$hash``
"@

if ($DryRun) { Write-Host "Would push main to $repo and release $tag with $setup.`n`n$notes"; exit 0 }

# Made as a draft, and only shown to anyone once the setup is on it.
Invoke-Git push -q origin main | Out-Null
$body = @{ tag_name = $tag; target_commitish = (Invoke-Git rev-parse HEAD); name = "Plex Server Extension $v"; body = $notes; draft = $true } | ConvertTo-Json
$rel = Invoke-RestMethod "$api/releases" -Method Post -Headers $h -Body $body -ContentType 'application/json'
try {
    $up = "https://uploads.github.com/repos/$repo/releases/$($rel.id)/assets?name=PlexServerExtensionSetup.exe"
    $a = Invoke-RestMethod $up -Method Post -Headers $h -InFile $setup -ContentType 'application/octet-stream'
    if ($a.size -ne (Get-Item $setup).Length) { throw "the upload is $($a.size) bytes, not $((Get-Item $setup).Length)" }
    $rel = Invoke-RestMethod "$api/releases/$($rel.id)" -Method Patch -Headers $h -Body (@{ draft = $false } | ConvertTo-Json) -ContentType 'application/json'
} catch {
    # A release with no setup is worse than none: take it away (and its tag) so the next run tries again.
    Invoke-RestMethod "$api/releases/$($rel.id)" -Method Delete -Headers $h | Out-Null
    Invoke-RestMethod "$api/git/refs/tags/$tag" -Method Delete -Headers $h -ErrorAction SilentlyContinue | Out-Null
    throw "The setup couldn't be put on the release, so it was taken back: $_"
}
Invoke-Git fetch -q --tags origin | Out-Null
Write-Host "Released $tag`: $($rel.html_url)"
