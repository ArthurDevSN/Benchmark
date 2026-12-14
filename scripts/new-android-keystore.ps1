# Creates the Android release signing key and the git-ignored environment.json that the Android head reads in Release
# builds. Asks for the keystore password, creates a PKCS12 keystore with keytool (outside the repository by default) and
# writes src/HardwareBenchmark.Android/environment.json. Back up the keystore and keep the password in a password
# manager: updates to an installed or published app must be signed with the same key.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File scripts/new-android-keystore.ps1 [-KeyStore <path>] [-Alias <name>]
[CmdletBinding()]
param(
    [string]$KeyStore = (Join-Path $env:USERPROFILE 'hardwarebenchmark.keystore'),
    [string]$Alias = 'hardwarebenchmark',
    [string]$DistinguishedName = 'CN=HardwareBenchmark'
)
$ErrorActionPreference = 'Stop'

$KeyStore = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($KeyStore)
$config = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\src\HardwareBenchmark.Android\environment.json'))
if (Test-Path -LiteralPath $KeyStore) { throw "A keystore already exists at '$KeyStore'; it was left untouched." }
if (Test-Path -LiteralPath $config) { throw "'$config' already exists; delete it to create a new key." }

$keytool = @(
    if ($env:JAVA_HOME) { Join-Path $env:JAVA_HOME 'bin\keytool.exe' }
    Get-ChildItem "$env:ProgramFiles\Android\openjdk\*\bin\keytool.exe" -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | ForEach-Object FullName
    (Get-Command keytool.exe -ErrorAction SilentlyContinue).Source
) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
if (-not $keytool) { throw 'keytool.exe not found: install a JDK or set JAVA_HOME.' }

function Read-Password([string]$Prompt) {
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR((Read-Host -Prompt $Prompt -AsSecureString))
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}
function ConvertTo-JsonString([string]$Value) { '"' + $Value.Replace('\', '\\').Replace('"', '\"') + '"' }

$password = Read-Password 'Keystore password (at least 6 characters)'
if ($password.Length -lt 6) { throw 'The password must have at least 6 characters.' }
if ((Read-Password 'Repeat the password') -cne $password) { throw 'The passwords do not match.' }

$null = New-Item -ItemType Directory -Force -Path (Split-Path -Parent $KeyStore)
$env:HB_KEYSTORE_PASSWORD = $password
try {
    & $keytool -genkeypair -keystore $KeyStore -storetype PKCS12 -alias $Alias -keyalg RSA -keysize 2048 -validity 10000 `
        -dname $DistinguishedName '-storepass:env' HB_KEYSTORE_PASSWORD '-keypass:env' HB_KEYSTORE_PASSWORD
    if ($LASTEXITCODE -ne 0) { throw "keytool failed with exit code $LASTEXITCODE." }
}
finally { Remove-Item Env:HB_KEYSTORE_PASSWORD -ErrorAction SilentlyContinue }

$json = @"
{
  "androidSigning": {
    "keyStore": $(ConvertTo-JsonString $KeyStore),
    "keyAlias": $(ConvertTo-JsonString $Alias),
    "storePassword": $(ConvertTo-JsonString $password),
    "keyPassword": $(ConvertTo-JsonString $password)
  }
}
"@
[IO.File]::WriteAllText($config, $json + [Environment]::NewLine, (New-Object Text.UTF8Encoding $false))
Write-Host "Keystore: $KeyStore"
Write-Host "Settings: $config"
Write-Host 'Back up the keystore and keep the password in a password manager.'
