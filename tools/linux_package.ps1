# Makes dist\StormKeeper-linux-<x64|arm64>.tar.gz: the Linux version for a Plex that's installed without Docker, with its
# installer. .NET is inside, so nothing has to be installed first. Made here with .NET alone; publishes nothing.
# dist\linux-built-from.txt says what they were built from, which .NET is in them, and their SHA-256: release.ps1 looks there.
param([ValidateSet('x64', 'arm64')][string[]]$For = @('x64', 'arm64'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$proj = "$root\linux\StormKeeper.Linux.csproj"
$v = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ }
$dist = (New-Item -ItemType Directory -Force "$root\dist").FullName
$runs = [IO.UnixFileMode]'UserRead,UserWrite,UserExecute,GroupRead,GroupExecute,OtherRead,OtherExecute'      # (755, and 644)
$plain = [IO.UnixFileMode]'UserRead,UserWrite,GroupRead,OtherRead'
$stamp = "$dist\linux-built-from.txt"
Remove-Item $stamp -ErrorAction SilentlyContinue
$from = & "$PSScriptRoot\release.ps1" -LinuxSource
$nets = @(); $made = @()
# (where the parts of .NET and SQLite that go in were downloaded to, with their licences)
$packs = (& dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', ''
if ($LASTEXITCODE -or -not (Test-Path $packs)) { throw "NuGet's folder of packages wasn't found" }
$sqlite = (([xml](Get-Content $proj)).Project.ItemGroup.PackageReference | Where-Object Include -eq 'SourceGear.sqlite3').Version

function Add-Entry($tar, $name, $bytes, $mode) {
    $e = [Formats.Tar.PaxTarEntry]::new([Formats.Tar.TarEntryType]::RegularFile, "stormkeeper/$name")
    $e.Mode = $mode; $e.ModificationTime = [DateTimeOffset]::UtcNow
    $e.DataStream = [IO.MemoryStream]::new([byte[]]$bytes)
    $tar.WriteEntry($e)
}
# (whatever line endings Git gave them here, they're Linux's there)
function Get-LinuxText($file) { , [Text.Encoding]::UTF8.GetBytes([IO.File]::ReadAllText($file).Replace("`r`n", "`n")) }

foreach ($arch in $For) {
    # (a new folder each time, so nothing from an older build gets in)
    $out = "$root\linux\obj\package-$arch-$(Get-Date -Format yyyyMMddHHmmss)"
    & dotnet publish $proj -c Release -r "linux-$arch" --self-contained true -p:DebugType=none -o $out -v q -nologo
    if ($LASTEXITCODE) { throw "The build for $arch failed" }
    $net = (Get-Content "$out\StormKeeper.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
    $nets += $net.version
    # (a licence that isn't where it's expected stops it here)
    $licences = [ordered]@{ 'SQLite (SourceGear.sqlite3).txt' = "$packs\sourcegear.sqlite3\$sqlite\LICENSE.txt" }
    foreach ($n in $net) {
        $p = "$packs\$($n.name.ToLower()).runtime.linux-$arch\$($n.version)"
        $licences["$($n.name).txt"] = "$p\LICENSE.txt"; $licences["$($n.name) third-party notices.txt"] = "$p\THIRD-PARTY-NOTICES.TXT"
    }
    $to = "$dist\StormKeeper-linux-$arch.tar.gz"
    $file = [IO.File]::Create("$to.part")
    $gz = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionLevel]::SmallestSize)
    $tar = [Formats.Tar.TarWriter]::new($gz, [Formats.Tar.TarEntryFormat]::Pax, $false)
    try {
        foreach ($s in 'install.sh', 'stormkeeper.sh') { Add-Entry $tar $s (Get-LinuxText "$root\linux\native\$s") $runs }
        Add-Entry $tar 'stormkeeper.service' (Get-LinuxText "$root\linux\native\stormkeeper.service") $plain
        Add-Entry $tar 'built-for' ([Text.Encoding]::UTF8.GetBytes("$arch`n")) $plain
        # (its links to the rest of the guide go to GitHub: the rest isn't in here)
        $readme = [Text.Encoding]::UTF8.GetString((Get-LinuxText "$root\linux\README.md")).Replace('](../', '](https://github.com/Link1565v2/StormKeeper-Public/blob/main/')
        Add-Entry $tar 'README.md' ([Text.Encoding]::UTF8.GetBytes($readme)) $plain
        Add-Entry $tar 'LICENSE' (Get-LinuxText "$root\LICENSE") $plain
        foreach ($l in $licences.Keys) { Add-Entry $tar "licences/$l" (Get-LinuxText $licences[$l]) $plain }
        foreach ($f in Get-ChildItem $out -Recurse -File) {
            $n = [IO.Path]::GetRelativePath($out, $f.FullName).Replace('\', '/')
            Add-Entry $tar "bin/$n" ([IO.File]::ReadAllBytes($f.FullName)) ($n -in 'StormKeeper', 'createdump' ? $runs : $plain)
        }
    }
    finally { $tar.Dispose(); $gz.Dispose(); $file.Dispose() }
    Move-Item -Force "$to.part" $to
    $hash = (Get-FileHash $to -Algorithm SHA256).Hash
    $made += "$hash $(Split-Path $to -Leaf)"
    Write-Host "$to  ($v, .NET $($net[0].version), $([math]::Round((Get-Item $to).Length / 1MB)) MB, SHA-256 $hash)"
}
$nets = @($nets | Select-Object -Unique)
if ($nets.Count -ne 1) { throw "They have different versions of .NET in them: $nets" }
if ($made.Count -eq 2) { Set-Content $stamp (@($from, $v, $nets[0]) + $made) }
