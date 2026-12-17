<#
.SYNOPSIS
    KrioPC tek dosya çıktılarını üretir ve Inno Setup ile KrioPC_Kurulum_v0.4.0.exe kurulum sihirbazını derler.
#>

[CmdletBinding()]
param(
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot

# 1. Önce tek dosya yayınlama betiğini çalıştır
$publishScript = Join-Path $PSScriptRoot "publish.ps1"
if ($FrameworkDependent) {
    & $publishScript -FrameworkDependent
} else {
    & $publishScript
}

# 2. Inno Setup derleyicisini (ISCC.exe) bul
$possiblePaths = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)

$iscc = $possiblePaths | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}

if (-not $iscc) {
    Write-Warning "Inno Setup 6 (ISCC.exe) bu bilgisayarda kurulu değil."
    Write-Host "Kurulum sihirbazını (.exe) derlemek için şu komutu bir kez çalıştırabilirsiniz:" -ForegroundColor Yellow
    Write-Host "  winget install JRSoftware.InnoSetup" -ForegroundColor Cyan
    Write-Host "Ardından bu betiği yeniden çalıştırın." -ForegroundColor Yellow
    exit 0
}

$issPath = Join-Path $RepoRoot "installer\KrioPC.iss"
Write-Host "`nInno Setup ile kurulum sihirbazı derleniyor..." -ForegroundColor Cyan
& $iscc $issPath

if ($LASTEXITCODE -ne 0) {
    throw "Kurulum sihirbazı derlenemedi."
}

$installerDir = Join-Path $RepoRoot "out\installer"
Get-ChildItem $installerDir -Filter "KrioPC_Kurulum_*.exe" | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $RepoRoot $_.Name) -Force
}
Write-Host "`nKurulum sihirbazı hazır (ayrıca ana dizine kopyalandı):" -ForegroundColor Green
Get-ChildItem $installerDir | Format-Table Name, @{Label="Boyut (MB)"; Expression={[math]::Round($_.Length / 1MB, 2)}} -AutoSize
