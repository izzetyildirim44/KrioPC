<#
.SYNOPSIS
    KrioPC.App ve KrioPC.Service uygulamalarını Windows 10/11 (x64) için tek dosya (.exe) olarak yayınlar.
.DESCRIPTION
    Oluşturulan bağımsız (self-contained) dosyalar hedef bilgisayarda ayrıca .NET kurulumu gerektirmez.
    Çıktı klasörü: out\publish\
#>

[CmdletBinding()]
param(
    [string]$Runtime = "win-x64",
    [switch]$FrameworkDependent
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$OutputDir = Join-Path $RepoRoot "out\publish"
$SelfContained = if ($FrameworkDependent) { "false" } else { "true" }
$CompressSingleFile = $SelfContained

Write-Host "KrioPC tek dosya yayınlama başlatılıyor..." -ForegroundColor Cyan
Write-Host "Hedef çalışma zamanı: $Runtime | Bağımsız paket (Self-Contained): $SelfContained"

if (Test-Path $OutputDir) {
    Remove-Item $OutputDir -Recurse -Force
}
New-Item -ItemType Directory -Path $OutputDir | Out-Null

Write-Host "`n[1/2] KrioPC.App yayınlanıyor..." -ForegroundColor Yellow
dotnet publish (Join-Path $RepoRoot "src\KrioPC.App\KrioPC.App.csproj") `
    -c Release `
    -r $Runtime `
    --self-contained $SelfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=$CompressSingleFile `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) {
    throw "KrioPC.App yayınlama işlemi başarısız oldu."
}

Write-Host "`n[2/2] KrioPC.Service yayınlanıyor..." -ForegroundColor Yellow
dotnet publish (Join-Path $RepoRoot "src\KrioPC.Service\KrioPC.Service.csproj") `
    -c Release `
    -r $Runtime `
    --self-contained $SelfContained `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=$CompressSingleFile `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) {
    throw "KrioPC.Service yayınlama işlemi başarısız oldu."
}

Write-Host "`nYayınlama başarıyla tamamlandı! Çıktı dosyaları:" -ForegroundColor Green
Get-ChildItem $OutputDir | Format-Table Name, @{Label="Boyut (MB)"; Expression={[math]::Round($_.Length / 1MB, 2)}} -AutoSize
