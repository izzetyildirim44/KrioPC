<#
.SYNOPSIS
    KrioPC tek dosya çıktılarını üretir, isteğe bağlı olarak dijital imzalar ve Inno Setup ile kurulum sihirbazını derler.
.EXAMPLE
    # İmzasız normal derleme:
    .\scripts\build-installer.ps1
.EXAMPLE
    # PFX sertifikası ile imzalı derleme:
    .\scripts\build-installer.ps1 -PfxPath ".\private-keys\cert.pfx" -PfxPassword "parola"
.EXAMPLE
    # Sertifika deposu (EV USB Token / Trusted Signing) ile imzalı derleme:
    .\scripts\build-installer.ps1 -CertThumbprint "AB12CD34..."
#>

[CmdletBinding()]
param(
    [switch]$FrameworkDependent,
    [string]$PfxPath,
    [string]$PfxPassword,
    [string]$CertThumbprint,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$SignScript = Join-Path $PSScriptRoot "sign-binaries.ps1"
$ShouldSign = (-not [string]::IsNullOrWhiteSpace($PfxPath)) -or (-not [string]::IsNullOrWhiteSpace($CertThumbprint))

# 1. Tek dosya yayınlama
$publishScript = Join-Path $PSScriptRoot "publish.ps1"
if ($FrameworkDependent) {
    & $publishScript -FrameworkDependent
} else {
    & $publishScript
}

# 2. Uygulama dosyalarını dijital olarak imzala (sertifika verildiyse)
if ($ShouldSign) {
    Write-Host "`n[İmzalama 1/2] KrioPC.App.exe ve KrioPC.Service.exe imzalanıyor..." -ForegroundColor Cyan
    $appFiles = @(
        (Join-Path $RepoRoot "out\publish\KrioPC.App.exe"),
        (Join-Path $RepoRoot "out\publish\KrioPC.Service.exe")
    )
    & $SignScript -Files $appFiles -PfxPath $PfxPath -PfxPassword $PfxPassword -CertThumbprint $CertThumbprint -TimestampUrl $TimestampUrl
}

# 3. Inno Setup derleyicisini (ISCC.exe) bul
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
    Write-Host "Kurulum sihirbazını (.exe) derlemek için: winget install JRSoftware.InnoSetup" -ForegroundColor Yellow
    exit 0
}

$issPath = Join-Path $RepoRoot "installer\KrioPC.iss"
Write-Host "`nInno Setup ile kurulum sihirbazı derleniyor..." -ForegroundColor Cyan
& $iscc $issPath

if ($LASTEXITCODE -ne 0) {
    throw "Kurulum sihirbazı derlenemedi."
}

$installerDir = Join-Path $RepoRoot "out\installer"
$installerFiles = Get-ChildItem $installerDir -Filter "KrioPC_Kurulum_*.exe"

# 4. Üretilen kurulum sihirbazını da dijital olarak imzala (sertifika verildiyse)
if ($ShouldSign -and $installerFiles) {
    Write-Host "`n[İmzalama 2/2] Kurulum sihirbazı (.exe) imzalanıyor..." -ForegroundColor Cyan
    & $SignScript -Files ($installerFiles | Select-Object -ExpandProperty FullName) -PfxPath $PfxPath -PfxPassword $PfxPassword -CertThumbprint $CertThumbprint -TimestampUrl $TimestampUrl
}

$webDir = Join-Path $RepoRoot "web\evrakhane-kriopc"

# 5. Yalnızca değişen dosyalar için yerinde güncelleme yama paketi (.zip) üret
$issContent = Get-Content $issPath -Raw
$verMatch = [regex]::Match($issContent, '#define\s+MyAppVersion\s+"([^"]+)"')
$appVer = if ($verMatch.Success) { $verMatch.Groups[1].Value } else { "0.8.0" }
$patchZipPath = Join-Path $installerDir "KrioPC_Patch_v$appVer.zip"
if (Test-Path $patchZipPath) { Remove-Item $patchZipPath -Force }
Compress-Archive -Path @(
    (Join-Path $RepoRoot "out\publish\KrioPC.App.exe"),
    (Join-Path $RepoRoot "out\publish\KrioPC.Service.exe")
) -DestinationPath $patchZipPath -CompressionLevel Optimal

$installerFiles | ForEach-Object {
    Copy-Item $_.FullName (Join-Path $RepoRoot $_.Name) -Force
    if (Test-Path $webDir) {
        Copy-Item $_.FullName (Join-Path $webDir $_.Name) -Force
    }
}
if (Test-Path $webDir) {
    Copy-Item $patchZipPath (Join-Path $webDir (Split-Path $patchZipPath -Leaf)) -Force
}

Write-Host "`nKurulum sihirbazı ve yerinde yama paketi hazır:" -ForegroundColor Green
Get-ChildItem $installerDir | Format-Table Name, @{Label="Boyut (MB)"; Expression={[math]::Round($_.Length / 1MB, 2)}} -AutoSize
