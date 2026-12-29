<#
.SYNOPSIS
    Builds a self-contained Windows x64 VoidGuitar tray desktop app and packages it
    into an Inno Setup installer with bundled SoundFonts (.sf2).
#>
[CmdletBinding()]
param(
    [string]$Version = "",
    [string]$OutputBaseName = "",
    [string]$SoundfontsDir = "",
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot "publish\windows"
$stageSoundfontsDir = Join-Path $repoRoot "publish\soundfonts"
$artifactsDir = Join-Path $repoRoot "artifacts"

if ([string]::IsNullOrWhiteSpace($Version)) {
    $versionFile = Join-Path $repoRoot "version.json"
    if (Test-Path $versionFile) {
        $manifest = Get-Content -Raw $versionFile | ConvertFrom-Json
        if ($manifest.windows -and $manifest.windows.version) {
            $Version = [string]$manifest.windows.version
        } elseif ($manifest.version) {
            $Version = [string]$manifest.version
        }
    }
    if ([string]::IsNullOrWhiteSpace($Version)) {
        $Version = "1.0.0"
    }
}

if ([string]::IsNullOrWhiteSpace($OutputBaseName)) {
    $OutputBaseName = "VoidGuitar-v$Version-windows-setup"
}

if ([string]::IsNullOrWhiteSpace($SoundfontsDir)) {
    $SoundfontsDir = Join-Path $env:LOCALAPPDATA "VoidGuitar"
}

Write-Host "==> Publishing VoidGuitar.Web (win-x64, self-contained, v$Version)..." -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
dotnet publish (Join-Path $repoRoot "src\VoidGuitar.Web\VoidGuitar.Web.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:Version=$Version `
    -p:PublishSingleFile=false `
    -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

# Switch published apphost PE subsystem from CUI (3) to GUI (2) so launching VoidGuitar.Web.exe
# never flashes a console window, while keeping OutputType=Exe during publish so Microsoft.NET.Sdk.Web
# includes _framework/blazor.web.js in static web assets.
$exePath = Join-Path $publishDir "VoidGuitar.Web.exe"
if (Test-Path $exePath) {
    $bytes = [System.IO.File]::ReadAllBytes($exePath)
    $peOffset = [System.BitConverter]::ToInt32($bytes, 0x3C)
    $subsystemOffset = $peOffset + 24 + 68
    if ([System.BitConverter]::ToUInt16($bytes, $subsystemOffset) -eq 3) {
        $bytes[$subsystemOffset] = 2
        $bytes[$subsystemOffset + 1] = 0
        [System.IO.File]::WriteAllBytes($exePath, $bytes)
        Write-Host "==> Patched VoidGuitar.Web.exe PE subsystem to Windows GUI (no console window)." -ForegroundColor Cyan
    }
}

Write-Host "==> Staging SoundFont banks from $SoundfontsDir..." -ForegroundColor Cyan
if (Test-Path $stageSoundfontsDir) { Remove-Item -Recurse -Force $stageSoundfontsDir }
New-Item -ItemType Directory -Force -Path $stageSoundfontsDir | Out-Null

$requiredBanks = @("general.sf2", "guitars.sf2", "electric-live.sf2")
foreach ($bank in $requiredBanks) {
    $srcPath = Join-Path $SoundfontsDir $bank
    if (Test-Path $srcPath) {
        Copy-Item -Path $srcPath -Destination (Join-Path $stageSoundfontsDir $bank) -Force
        $sizeMb = [math]::Round((Get-Item $srcPath).Length / 1MB, 1)
        Write-Host "    + $bank ($sizeMb MB)"
    } else {
        Write-Warning "SoundFont bank not found: $srcPath (installer will still build, falling back to built-in soundfont)."
    }
}

if ($SkipInstaller) {
    Write-Host "==> SkipInstaller set. Published output ready at: $publishDir" -ForegroundColor Green
    exit 0
}

$isccCandidates = @(
    (Get-Command iscc.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
) | Where-Object { $_ -and (Test-Path $_) }

$iscc = $isccCandidates | Select-Object -First 1
if (-not $iscc) {
    throw "Inno Setup 6 (ISCC.exe) was not found. Install Inno Setup 6 (e.g. 'winget install JRSoftware.InnoSetup') or run with -SkipInstaller."
}

New-Item -ItemType Directory -Force -Path $artifactsDir | Out-Null
$issPath = Join-Path $repoRoot "installer\VoidGuitar.iss"
Write-Host "==> Compiling installer with Inno Setup ($iscc)..." -ForegroundColor Cyan
& $iscc `
    "/DAppVersion=$Version" `
    "/DPublishDir=$publishDir" `
    "/DSoundfontsDir=$stageSoundfontsDir" `
    "/DOutputDir=$artifactsDir" `
    "/DOutputBaseFilename=$OutputBaseName" `
    $issPath
if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed with exit code $LASTEXITCODE" }

$installerPath = Join-Path $artifactsDir "$OutputBaseName.exe"
$installerMb = [math]::Round((Get-Item $installerPath).Length / 1MB, 1)
Write-Host "==> Installer ready: $installerPath ($installerMb MB)" -ForegroundColor Green
