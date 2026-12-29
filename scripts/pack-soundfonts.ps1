<#
.SYNOPSIS
    Packs the 3 studio SoundFont banks (general.sf2, guitars.sf2, electric-live.sf2)
    into artifacts/voidguitar-soundfonts-v1.zip for attaching to GitHub Release 'assets-soundfonts-v1'.
#>
[CmdletBinding()]
param(
    [string]$SourceDir = (Join-Path $env:LOCALAPPDATA "VoidGuitar"),
    [string]$Tag = "assets-soundfonts-v1",
    [switch]$UploadToGitHub
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactsDir = Join-Path $repoRoot "artifacts"
$zipPath = Join-Path $artifactsDir "voidguitar-soundfonts-v1.zip"
$banks = @("general.sf2", "guitars.sf2", "electric-live.sf2")

$files = @()
foreach ($bank in $banks) {
    $p = Join-Path $SourceDir $bank
    if (-not (Test-Path $p)) {
        throw "Required SoundFont bank not found: $p"
    }
    $files += $p
}

New-Item -ItemType Directory -Force -Path $artifactsDir | Out-Null
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }

Write-Host "==> Creating $zipPath (this may take ~15-30 seconds for 468 MB)..." -ForegroundColor Cyan
Compress-Archive -Path $files -DestinationPath $zipPath -CompressionLevel Optimal

$zipMb = [math]::Round((Get-Item $zipPath).Length / 1MB, 1)
Write-Host "==> Created $zipPath ($zipMb MB)" -ForegroundColor Green

if ($UploadToGitHub) {
    $gh = Get-Command gh -ErrorAction SilentlyContinue
    if (-not $gh) {
        throw "GitHub CLI (gh) is not installed. Upload $zipPath manually to a GitHub Release tagged '$Tag'."
    }

    gh release view $Tag 2>$null | Out-Null
    if ($LASTEXITCODE -eq 0) {
        gh release upload $Tag $zipPath --clobber
    } else {
        gh release create $Tag $zipPath --title "VoidGuitar SoundFont Assets (v1)" --notes "Bundled studio SoundFont banks (general.sf2, guitars.sf2, electric-live.sf2) consumed by Windows installer release CI."
    }
    if ($LASTEXITCODE -ne 0) { throw "Failed to upload asset to GitHub Release '$Tag'." }
    Write-Host "==> Uploaded $zipPath to GitHub Release '$Tag'." -ForegroundColor Green
} else {
    Write-Host ""
    Write-Host "To publish for GitHub Actions release builds, run:" -ForegroundColor Yellow
    Write-Host "  gh release create $Tag `"$zipPath`" --title `"VoidGuitar SoundFont Assets (v1)`" --notes `"SoundFont banks for Windows installer CI`""
}
