[CmdletBinding()]
param(
    [string]$Repository = 'yashelter/VoidGuitar'
)

$ErrorActionPreference = 'Stop'
$secretNames = @('ANDROID_KEYSTORE_BASE64', 'ANDROID_KEYSTORE_PASS', 'ANDROID_KEY_ALIAS', 'ANDROID_KEY_PASS')
$existingJson = & gh secret list --repo $Repository --json name
if ($LASTEXITCODE -ne 0) { throw 'Failed to read GitHub secrets.' }
$existingNames = @($existingJson | ConvertFrom-Json | ForEach-Object { $_.name })
$configuredNames = @($secretNames | Where-Object { $_ -in $existingNames })
if ($configuredNames.Count -eq $secretNames.Count) {
    Write-Host 'Секреты подписи Android уже настроены. Ключ сохранён без изменений.'
    return
}
$signingDirectory = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/signing'
$keystorePath = Join-Path $signingDirectory 'voidguitar-release.keystore'
$passwordPath = Join-Path $signingDirectory 'password.clixml'
$hasBackup = (Test-Path -LiteralPath $keystorePath) -and (Test-Path -LiteralPath $passwordPath)
if ($configuredNames.Count -gt 0 -and !$hasBackup) {
    throw 'Signing secrets are incomplete. Restore the existing key instead of generating a replacement.'
}

$keytoolCommand = Get-Command keytool -ErrorAction SilentlyContinue
$keytoolPath = if ($keytoolCommand) { $keytoolCommand.Source } else {
    Get-ChildItem 'C:\Program Files\Java\*\bin\keytool.exe',
        'C:\Program Files\Microsoft\jdk*\bin\keytool.exe',
        'C:\Program Files\Android\openjdk\*\bin\keytool.exe',
        'C:\Program Files\Android\Android Studio\jbr\bin\keytool.exe' -ErrorAction SilentlyContinue |
        Select-Object -First 1 -ExpandProperty FullName
}
if (!$keytoolPath) { throw 'keytool was not found. Install a JDK.' }

if ($hasBackup) {
    $password = Import-Clixml -LiteralPath $passwordPath | ConvertFrom-SecureString -AsPlainText
} else {
    if (Test-Path -LiteralPath $keystorePath) { throw 'Existing signing key has no password backup.' }
    New-Item -ItemType Directory -Force -Path $signingDirectory | Out-Null
    $password = [Convert]::ToHexString([System.Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
    ConvertTo-SecureString $password -AsPlainText -Force | Export-Clixml -LiteralPath $passwordPath
}
$env:VOIDGUITAR_KEYSTORE_PASS = $password
$uploaded = $false
try {
    if (!$hasBackup) {
        & $keytoolPath -genkeypair -keystore $keystorePath -alias voidguitar -keyalg RSA -keysize 2048 -validity 10000 `
            -storepass:env VOIDGUITAR_KEYSTORE_PASS -keypass:env VOIDGUITAR_KEYSTORE_PASS -dname 'CN=VoidGuitar, O=VoidGuitar, C=US'
        if ($LASTEXITCODE -ne 0) { throw 'Failed to generate the Android signing key.' }
    }

    $values = @{
        ANDROID_KEYSTORE_BASE64 = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes($keystorePath))
        ANDROID_KEYSTORE_PASS = $password
        ANDROID_KEY_ALIAS = 'voidguitar'
        ANDROID_KEY_PASS = $password
    }
    foreach ($name in $secretNames) {
        $values[$name] | & gh secret set $name --repo $Repository
        if ($LASTEXITCODE -ne 0) { throw "Failed to upload GitHub secret: $name" }
    }
    $uploaded = $true
    Write-Host 'Постоянный ключ подписи Android загружен в GitHub Secrets.'
}
finally {
    $env:VOIDGUITAR_KEYSTORE_PASS = $null
    if ($uploaded) {
        Remove-Item -LiteralPath $keystorePath, $passwordPath -Force
    }
}
