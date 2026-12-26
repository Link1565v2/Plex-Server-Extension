# The .NET Desktop Runtime the setup offers to install where it's missing: its version, address and SHA-256 are in tools\dotnet.iss.
# With nothing: is that still Microsoft's newest for this .NET? 0: yes. 1: no, there's a newer one. (publish.ps1 asks before each release.)
# -Update writes the newest one to dotnet.iss: downloaded to be looked at, never run, and only taken with the SHA-512 in
# Microsoft's own list of releases and Microsoft's signature.
param([switch]$Update)
$ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'
$file = "$PSScriptRoot\dotnet.iss"
$is = @{}; foreach ($m in Select-String -Path $file -Pattern '^#define (\w+) "(.*)"$') { $is[$m.Matches[0].Groups[1].Value] = $m.Matches[0].Groups[2].Value }
$major = $is.DotNetMajor
$all = (Invoke-WebRequest "https://builds.dotnet.microsoft.com/dotnet/release-metadata/$major.0/releases.json" -UseBasicParsing).Content | ConvertFrom-Json
$new = $all.'latest-runtime'
if ($new -notmatch "^$major\.0\.\d+$") { throw "Not a version expected: $new" }
if ([DateTime]$all.'eol-date' -lt (Get-Date).AddMonths(6)) { Write-Warning ".NET $major gets no more security fixes after $(([DateTime]$all.'eol-date').ToString('d MMMM yyyy')): move to a newer one" }
if (-not $Update) {
    if ($new -eq $is.DotNetVersion) { Write-Host ".NET $new is the newest"; exit 0 }
    Write-Host "The setup installs .NET $($is.DotNetVersion), and $new is out: run tools\dotnet_runtime.ps1 -Update, then commit tools\dotnet.iss"; exit 1
}
$desktop = ($all.releases | Where-Object { $_.windowsdesktop.version -eq $new } | Select-Object -First 1).windowsdesktop
$f = $desktop.files | Where-Object { $_.rid -eq 'win-x64' -and $_.name -like '*.exe' }
if (@($f).Count -ne 1 -or $f.url -notlike 'https://builds.dotnet.microsoft.com/*') { throw "Microsoft's list has no setup expected for $new" }
$tmp = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).exe"
try {
    Invoke-WebRequest $f.url -OutFile $tmp -UseBasicParsing
    if ((Get-FileHash $tmp -Algorithm SHA512).Hash -ne $f.hash) { throw "What came isn't what Microsoft's list says" }
    $s = Get-AuthenticodeSignature $tmp
    if ($s.Status -ne 'Valid' -or $s.SignerCertificate.Subject -notlike '*O=Microsoft Corporation,*') { throw "It isn't signed by Microsoft: $($s.Status)" }
    @"
; Microsoft's .NET Desktop Runtime that setup.iss offers to install where it's missing. Written by tools\dotnet_runtime.ps1 -Update.
#define DotNetMajor "$major"
#define DotNetVersion "$new"
#define DotNetUrl "$($f.url)"
#define DotNetSha256 "$((Get-FileHash $tmp).Hash.ToLower())"
#define DotNetMB "$([Math]::Round((Get-Item $tmp).Length / 1e6))"
"@ | Set-Content $file
} finally { Remove-Item $tmp -ErrorAction SilentlyContinue }
Write-Host "tools\dotnet.iss is $new"
