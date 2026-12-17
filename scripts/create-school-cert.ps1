<#
.SYNOPSIS
    Yalnızca okul içi laboratuvar bilgisayarları için yerel Kod İmzalama sertifikası (.pfx + .cer) üretir.
.DESCRIPTION
    Üretilen .cer dosyası okul bilgisayarlarında "Güvenilen Kök Sertifika Yetkilileri" deposuna
    bir kez eklendiğinde okul ağındaki bilgisayarlarda SmartScreen / Bilinmeyen Yayımcı uyarısı kalkar.
    (İnternetten herkese dağıtım için Microsoft Trusted Signing veya ticari OV/EV sertifikası gerekir.)
#>

[CmdletBinding()]
param(
    [string]$SubjectName = "CN=KrioPC Okul Yayimcisi (evrakhane.com.tr)",
    [string]$Password = "KrioPC2026!",
    [int]$ValidYears = 5
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$KeyDir = Join-Path $RepoRoot "private-keys"
New-Item -ItemType Directory -Path $KeyDir -Force | Out-Null

$pfxPath = Join-Path $KeyDir "kriopc-school-codesign.pfx"
$cerPath = Join-Path $KeyDir "kriopc-school-codesign.cer"

$cert = New-SelfSignedCertificate `
    -Type CodeSigningCert `
    -Subject $SubjectName `
    -CertStoreLocation "Cert:\CurrentUser\My" `
    -KeyAlgorithm RSA `
    -KeyLength 3072 `
    -HashAlgorithm SHA256 `
    -NotAfter (Get-Date).AddYears($ValidYears)

$securePass = ConvertTo-SecureString $Password -AsPlainText -Force
Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $securePass | Out-Null
Export-Certificate -Cert $cert -FilePath $cerPath | Out-Null

Write-Host "Yerel okul kod imzalama sertifikası üretildi:" -ForegroundColor Green
Write-Host "  Gizli PFX (yalnızca sizde kalsın) : $pfxPath"
Write-Host "  Genel CER (okul PC'lerine eklenir): $cerPath"
Write-Host "  Parmak İzi (Thumbprint)           : $($cert.Thumbprint)"
Write-Host "`nİmzalı kurulum üretmek için:" -ForegroundColor Cyan
Write-Host "  powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1 -PfxPath `"$pfxPath`" -PfxPassword `"$Password`""
