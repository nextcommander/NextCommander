<#
.SYNOPSIS
  Creates the self-signed certificate that signs the macOS app on this Mac (personal use; not an Apple Developer ID).

.DESCRIPTION
  An ad-hoc signature ties the app's identity to the hash of the build, so macOS' privacy permissions (Full Disk Access
  for the Trash, Files and Folders, the microphone, Automation ...) were lost with every new version: the switch stayed
  on in System Settings but applied to the old build. Signed with one certificate, the designated requirement is the
  bundle id and that certificate, the same for every build, and the permissions stay.

  The certificate (common name "NextCommander Local Signing", code signing, 10 years) and its private key go into the
  login keychain; codesign may use the key without asking. build/publish.ps1 finds it there by that name and signs the
  app with it (another name: $env:MACOS_LOCAL_IDENTITY; a Developer ID in $env:MACOS_SIGN_IDENTITY still wins).
  The certificate need not be trusted: codesign signs with it all the same, and the permissions follow the signature.

  After the first build signed with it, macOS asks for each permission once more (or remove NextCommander from
  Privacy & Security > Full Disk Access and add it again); later versions keep them.

.EXAMPLE
  pwsh ./build/macos/new-signing-certificate.ps1
#>
param(
    [string]$Name = 'NextCommander Local Signing'
)
$ErrorActionPreference = 'Stop'
if (-not $IsMacOS) { throw 'This script runs on macOS.' }

$keychain = (security default-keychain -d user).Trim().Trim('"')
security find-certificate -c $Name $keychain 2>&1 | Out-Null
if ($LASTEXITCODE -eq 0) {
    Write-Host "Existing certificate: $Name in $keychain"
    exit 0
}

$work = Join-Path ([IO.Path]::GetTempPath()) ("nc-signing-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
    $config = Join-Path $work 'openssl.cnf'
    Set-Content $config -Encoding ascii -Value @"
[req]
distinguished_name = dn
x509_extensions = ext
prompt = no
[dn]
CN = $Name
[ext]
basicConstraints = critical, CA:false
keyUsage = critical, digitalSignature
extendedKeyUsage = critical, codeSigning
subjectKeyIdentifier = hash
"@
    # The system's openssl (LibreSSL) writes a .p12 the keychain reads; OpenSSL 3's default one it refuses.
    $openssl = '/usr/bin/openssl'
    & $openssl req -x509 -newkey rsa:3072 -sha256 -days 3650 -nodes -config $config `
        -keyout "$work/key.pem" -out "$work/cert.pem" 2>$null
    if ($LASTEXITCODE -ne 0) { throw 'openssl req failed' }
    # a random password only for the transfer into the keychain
    $password = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(16))
    & $openssl pkcs12 -export -inkey "$work/key.pem" -in "$work/cert.pem" -name $Name `
        -out "$work/identity.p12" -passout "pass:$password"
    if ($LASTEXITCODE -ne 0) { throw 'openssl pkcs12 failed' }
    security import "$work/identity.p12" -k $keychain -P $password -T /usr/bin/codesign
    if ($LASTEXITCODE -ne 0) { throw 'security import failed' }
    Write-Host "Created certificate: $Name in $keychain"
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
