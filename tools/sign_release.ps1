# Makes release.json for a setup, and release.json.sig, its signature (ECDSA P-256 with SHA-256, base64): run by release.ps1.
# Then checks it with the public key the app has (src\Updates.cs), or -Public, so one signed with the wrong key never gets out.
# The key is only read: it's never printed.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][long]$Built, [string]$Notes = '', [switch]$Beta,
      [Parameter(Mandatory)][string]$Key, [Parameter(Mandatory)][string]$Out, [string]$Public)
$ErrorActionPreference = 'Stop'
if (-not $Public) {
    if ((Get-Content "$(Split-Path $PSScriptRoot)\src\Updates.cs" -Raw) -notmatch 'PublicKey = "([^"]+)"') { throw 'src\Updates.cs has no PublicKey' }
    $Public = $Matches[1]
}
$list = [ordered]@{ version = $Version; size = (Get-Item $Setup).Length; sha256 = (Get-FileHash $Setup -Algorithm SHA256).Hash.ToLower(); beta = [bool]$Beta; built = $Built; notes = $Notes }
$bytes = [Text.UTF8Encoding]::new($false).GetBytes(($list | ConvertTo-Json))

$pem = (Get-Content $Key | Where-Object { $_ -notmatch '^-----' }) -join ''
$k = [Security.Cryptography.CngKey]::Import([Convert]::FromBase64String($pem), [Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob)
$signer = [Security.Cryptography.ECDsaCng]::new($k)
$sig = $signer.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256)
$signer.Dispose(); $k.Dispose()

# (the public half: 27 bytes that say "a P-256 key", then the point. Windows wants its own 8 instead)
$raw = [Convert]::FromBase64String($Public)
$blob = [byte[]](0x45, 0x43, 0x53, 0x31, 32, 0, 0, 0) + $raw[27..90]
$p = [Security.Cryptography.CngKey]::Import([byte[]]$blob, [Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
if (-not [Security.Cryptography.ECDsaCng]::new($p).VerifyData($bytes, $sig, [Security.Cryptography.HashAlgorithmName]::SHA256)) {
    throw "$Key isn't the key this app's updates are signed with (PublicKey in src\Updates.cs), so nothing was released"
}
[IO.File]::WriteAllBytes("$Out\release.json", $bytes)
[IO.File]::WriteAllText("$Out\release.json.sig", [Convert]::ToBase64String($sig))
Write-Host "Signed release.json for $Version"
