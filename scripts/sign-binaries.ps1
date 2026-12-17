<#
.SYNOPSIS
    KrioPC çalıştırılabilir (.exe) dosyalarını SHA-256 ve RFC 3161 zaman damgası ile dijital olarak imzalar.
.EXAMPLE
    .\scripts\sign-binaries.ps1 -Files @("out\publish\KrioPC.App.exe") -PfxPath "private-keys\cert.pfx" -PfxPassword "parola"
.EXAMPLE
    .\scripts\sign-binaries.ps1 -Files @("out\installer\KrioPC_Kurulum_v0.6.0.exe") -CertThumbprint "AB12CD34..."
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string[]]$Files,

    [string]$PfxPath,
    [string]$PfxPassword,
    [string]$CertThumbprint,
    [string]$TimestampUrl = "http://timestamp.digicert.com"
)

$ErrorActionPreference = "Stop"

function Find-SignTool {
    $cmd = Get-Command "signtool.exe" -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $kitRoots = @(
        "${env:ProgramFiles(x86)}\Windows Kits\10\bin",
        "${env:ProgramFiles}\Windows Kits\10\bin"
    )

    foreach ($root in $kitRoots) {
        if (Test-Path $root) {
            $found = Get-ChildItem $root -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -match "\\x64\\" } |
                Sort-Object FullName -Descending |
                Select-Object -First 1
            if ($found) { return $found.FullName }
        }
    }

    return $null
}

$signtool = Find-SignTool

foreach ($file in $Files) {
    if (-not (Test-Path $file)) {
        throw "İmzalanacak dosya bulunamadı: $file"
    }

    Write-Host "İmzalanıyor: $file" -ForegroundColor Cyan

    if ($signtool) {
        $argsList = @("sign", "/fd", "SHA256", "/tr", $TimestampUrl, "/td", "SHA256")
        if (-not [string]::IsNullOrWhiteSpace($PfxPath)) {
            $argsList += @("/f", $PfxPath)
            if (-not [string]::IsNullOrWhiteSpace($PfxPassword)) {
                $argsList += @("/p", $PfxPassword)
            }
        }
        elseif (-not [string]::IsNullOrWhiteSpace($CertThumbprint)) {
            $argsList += @("/sha1", $CertThumbprint)
        }
        else {
            throw "Lütfen -PfxPath veya -CertThumbprint parametresini belirtin."
        }

        $argsList += $file
        & $signtool @argsList
        if ($LASTEXITCODE -ne 0) {
            throw "signtool imzalama başarısız oldu: $file"
        }
    }
    else {
        # Windows SDK signtool yoksa PowerShell Set-AuthenticodeSignature ile imzala
        $cert = $null
        if (-not [string]::IsNullOrWhiteSpace($PfxPath)) {
            $securePass = if ([string]::IsNullOrWhiteSpace($PfxPassword)) {
                New-Object System.Security.SecureString
            } else {
                ConvertTo-SecureString $PfxPassword -AsPlainText -Force
            }
            $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($PfxPath, $securePass)
        }
        elseif (-not [string]::IsNullOrWhiteSpace($CertThumbprint)) {
            $cert = Get-ChildItem "Cert:\CurrentUser\My\$CertThumbprint","Cert:\LocalMachine\My\$CertThumbprint" -ErrorAction SilentlyContinue | Select-Object -First 1
        }

        if (-not $cert) {
            throw "Kod imzalama sertifikası yüklenemedi."
        }

        $sigResult = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $TimestampUrl
        if ($sigResult.Status -ne "Valid" -and $sigResult.Status -ne "UnknownError") {
            throw "Set-AuthenticodeSignature başarısız oldu: $($sigResult.StatusMessage)"
        }
    }
}

Write-Host "Dijital imzalama tamamlandı." -ForegroundColor Green
