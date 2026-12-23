# Makes the key pair releases are signed with (ECDSA P-256), once per project: a fork needs its own.
# The private half goes in private\release-signing (not in git), and is never printed. Back it up somewhere safe: without it,
# installed copies can't be sent another update. The public half is printed, for PublicKey in src\Updates.cs (or a feed.json).
param([string]$To = "$(Split-Path $PSScriptRoot)\private\release-signing\plex-server-extension-release-key.pem")
$ErrorActionPreference = 'Stop'
if (Test-Path $To) { throw "There's a key at $To already. It's never written over" }
New-Item -ItemType Directory -Force (Split-Path $To) | Out-Null
$how = [Security.Cryptography.CngKeyCreationParameters]::new()
$how.ExportPolicy = [Security.Cryptography.CngExportPolicies]::AllowPlaintextExport
$k = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256, [NullString]::Value, $how)      # (no name: only ever in the file)
$private = [Convert]::ToBase64String($k.Export([Security.Cryptography.CngKeyBlobFormat]::Pkcs8PrivateBlob), 'InsertLineBreaks')
[IO.File]::WriteAllText($To, "-----BEGIN PRIVATE KEY-----`n$($private -replace "`r", '')`n-----END PRIVATE KEY-----`n")
$point = $k.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
$k.Dispose()
$head = [Convert]::FromBase64String('MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE')
Write-Host "The private key is at $To. Back it up."
Write-Host 'The public key:'
[Convert]::ToBase64String([byte[]]($head + $point[8..71]))
