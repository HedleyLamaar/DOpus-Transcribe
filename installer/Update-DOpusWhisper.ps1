#Requires -Version 5.1
<#
.SYNOPSIS
    One-line updater for DOpusWhisper from GitHub Releases.
.EXAMPLE
    irm https://raw.githubusercontent.com/HedleyLamaar/DOpus-Transcribe/main/installer/Update-DOpusWhisper.ps1 | iex
#>
param(
    [string]$Repo = "HedleyLamaar/DOpus-Transcribe",
    [switch]$DownloadDiarizationModels
)

$ErrorActionPreference = "Stop"

$AssetUrl = "https://github.com/$Repo/releases/latest/download/DOpusWhisper-win-x64.zip"
$TempRoot = Join-Path $env:TEMP ("DOpusWhisper-Update-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
$ZipPath  = Join-Path $TempRoot "DOpusWhisper-win-x64.zip"

try {
    New-Item -ItemType Directory -Path $TempRoot -Force | Out-Null

    Write-Host "Stopping DOpusWhisper.App (if running)..." -ForegroundColor Cyan
    Get-Process -Name "DOpusWhisper.App" -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 400

    Write-Host "Downloading latest release from $AssetUrl..." -ForegroundColor Cyan
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    Invoke-WebRequest -Uri $AssetUrl -OutFile $ZipPath -UseBasicParsing

    Write-Host "Extracting package..." -ForegroundColor Cyan
    Expand-Archive -Path $ZipPath -DestinationPath $TempRoot -Force

    $Installer = Join-Path $TempRoot "DOpusWhisper-win-x64\Install-DOpusWhisper.ps1"
    if (-not (Test-Path $Installer)) {
        throw "Installer not found at $Installer"
    }

    Write-Host "Running installer..." -ForegroundColor Cyan
    if ($DownloadDiarizationModels) {
        & $Installer -DownloadDiarizationModels
    } else {
        & $Installer
    }

    Write-Host "`nDOpus Transcribe updated successfully!" -ForegroundColor Green
}
finally {
    if (Test-Path $TempRoot) {
        Remove-Item -Path $TempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
