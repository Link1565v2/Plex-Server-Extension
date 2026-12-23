# Makes dist\ffmpeg-<version>-source.zip: the source of the ffmpeg in the setup, and of the libraries in it, which its licence (GPL
# version 3, section 6) says goes beside it. What's in it is listed in ffmpeg.json: Git commits (a commit's own name is its
# checksum), and files with their SHA-256. All kept in cache\ffmpeg-source, so only a new ffmpeg downloads anything (about 5 minutes).
# -Check only says whether the one in dist has everything on the list (exit code 0: it has).
#
# A new ffmpeg: put its version, address and SHA-256 in ffmpeg.json, and go through the libraries. Their versions are at the end of
# the README.txt that comes with it; the rest (from MSYS2, or named by media-autobuild_suite, which builds it) are in the programs' own text.
param([switch]$Check)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$ff = Get-Content "$PSScriptRoot\ffmpeg.json" -Raw | ConvertFrom-Json
$out = "$root\dist\ffmpeg-$($ff.version)-source.zip"
$cache = "$root\cache\ffmpeg-source"
$all = @($ff.git | ForEach-Object { "$($_.name)-$($_.commit.Substring(0, 12)).tar.gz" }) + @($ff.files | ForEach-Object { Split-Path $_.url -Leaf })
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

if ($Check) {
    if (-not (Test-Path $out)) { exit 1 }
    $z = [IO.Compression.ZipFile]::OpenRead($out)
    try { $in = @($z.Entries | Where-Object Length -gt 0 | ForEach-Object FullName) } finally { $z.Dispose() }
    exit [int][bool]@(@($all) + 'SOURCES.txt' | Where-Object { $in -notcontains $_ }).Count
}

New-Item -ItemType Directory -Force $cache, "$root\dist" | Out-Null
function Invoke-Git { $ErrorActionPreference = 'Continue'; $o = & git @args 2>&1; if ($LASTEXITCODE) { throw "git $args failed: $o" }; $o }
foreach ($g in $ff.git) {
    $to = "$cache\$($g.name)-$($g.commit.Substring(0, 12)).tar.gz"
    if (Test-Path $to) { continue }
    Write-Host "$($g.name) $($g.version)"
    $repo = "$cache\$($g.name).git"
    if (Test-Path $repo) { Remove-Item $repo -Recurse -Force }
    Invoke-Git init -q --bare $repo | Out-Null
    # (just that commit; a few servers only give whole branches)
    try { Invoke-Git -C $repo fetch -q --depth 1 $g.git $g.commit | Out-Null } catch { Invoke-Git -C $repo fetch -q $g.git '+refs/heads/*:refs/heads/*' | Out-Null }
    Invoke-Git -C $repo -c core.autocrlf=false archive --format=tar.gz "--prefix=$($g.name)/" -o "$to.part" $g.commit | Out-Null
    Move-Item "$to.part" $to
    Remove-Item $repo -Recurse -Force
}
foreach ($f in $ff.files) {
    $to = "$cache\$(Split-Path $f.url -Leaf)"
    if (-not (Test-Path $to)) {
        Write-Host (Split-Path $f.url -Leaf)
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest $f.url -OutFile "$to.part" -UseBasicParsing
        Move-Item "$to.part" $to
    }
    if ((Get-FileHash $to).Hash -ne $f.sha256) { throw "Not the file expected: $to (delete it to download it again)" }
}

$list = ($ff.git | ForEach-Object { "$($_.name)  ($($_.version))`r`n    $($_.git)  commit $($_.commit)" }) + ($ff.files | ForEach-Object { "$(Split-Path $_.url -Leaf)`r`n    $($_.url)`r`n    SHA-256 $($_.sha256)" })
$text = @"
The source code of the FFmpeg $($ff.version) that comes with StormKeeper (ffmpeg.exe and ffprobe.exe), and of the libraries in it.

The programs are Gyan Doshi's "essentials" build, not changed in any way: $($ff.url)
FFmpeg as a whole is under the GNU General Public License, version 3. Each library's own licence is in its source here.

How it was built: with media-autobuild_suite (here, with its patches), on MSYS2, with GCC. "ffmpeg -version" says the options FFmpeg was
configured with. The mingw-w64 files are MSYS2's source packages, each with its original source and the script that builds it.
GCC's and mingw-w64's own runtime parts aren't here: their licences let programs built with them be given out without.

The builder's notes, or the programs themselves, say which version of each it was, but for these: fontconfig and libxml2 are the ones
media-autobuild_suite would have taken on the day of the build; libiconv is one of the two here.
Anything missing or wrong? Say so at https://github.com/Link1565v2/StormKeeper-Public/issues and it'll be put right.

$($list -join "`r`n")
"@
if (Test-Path "$out.part") { Remove-Item "$out.part" }
$z = [IO.Compression.ZipFile]::Open("$out.part", 'Create')
try {
    $w = [IO.StreamWriter]::new($z.CreateEntry('SOURCES.txt').Open()); $w.Write($text); $w.Dispose()
    # (they're packed already)
    foreach ($n in $all) { [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($z, "$cache\$n", $n, 'NoCompression') }
} finally { $z.Dispose() }
Move-Item "$out.part" $out -Force
Write-Host "$out ($([math]::Round((Get-Item $out).Length / 1MB)) MB)"
