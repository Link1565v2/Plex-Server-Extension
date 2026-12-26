# Makes dist\StormKeeper-linux-<x64|arm64>.tar.gz: the Linux version for a Plex that's installed without Docker, with its
# installer. .NET is inside, so nothing has to be installed first. Made here with .NET alone; publishes nothing.
param([ValidateSet('x64', 'arm64')][string[]]$For = @('x64', 'arm64'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$proj = "$root\linux\StormKeeper.Linux.csproj"
$v = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ }
$dist = (New-Item -ItemType Directory -Force "$root\dist").FullName
$runs = [IO.UnixFileMode]'UserRead,UserWrite,UserExecute,GroupRead,GroupExecute,OtherRead,OtherExecute'      # (755, and 644)
$plain = [IO.UnixFileMode]'UserRead,UserWrite,GroupRead,OtherRead'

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
    $to = "$dist\StormKeeper-linux-$arch.tar.gz"
    $file = [IO.File]::Create("$to.part")
    $gz = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionLevel]::SmallestSize)
    $tar = [Formats.Tar.TarWriter]::new($gz, [Formats.Tar.TarEntryFormat]::Pax, $false)
    try {
        foreach ($s in 'install.sh', 'stormkeeper.sh') { Add-Entry $tar $s (Get-LinuxText "$root\linux\native\$s") $runs }
        Add-Entry $tar 'stormkeeper.service' (Get-LinuxText "$root\linux\native\stormkeeper.service") $plain
        Add-Entry $tar 'built-for' ([Text.Encoding]::UTF8.GetBytes("$arch`n")) $plain
        Add-Entry $tar 'README.md' (Get-LinuxText "$root\linux\README.md") $plain
        Add-Entry $tar 'LICENSE' (Get-LinuxText "$root\LICENSE") $plain
        foreach ($f in Get-ChildItem $out -Recurse -File) {
            $n = [IO.Path]::GetRelativePath($out, $f.FullName).Replace('\', '/')
            Add-Entry $tar "bin/$n" ([IO.File]::ReadAllBytes($f.FullName)) ($n -in 'StormKeeper', 'createdump' ? $runs : $plain)
        }
    }
    finally { $tar.Dispose(); $gz.Dispose(); $file.Dispose() }
    Move-Item -Force "$to.part" $to
    Write-Host "$to  ($v, $([math]::Round((Get-Item $to).Length / 1MB)) MB, SHA-256 $((Get-FileHash $to -Algorithm SHA256).Hash.ToLower()))"
}
