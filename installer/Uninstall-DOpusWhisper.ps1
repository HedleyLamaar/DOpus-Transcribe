<#
.SYNOPSIS
  Uninstalls DOpusWhisper sidecar app and Directory Opus 13 script add-in.
  Preserves user settings, queue, and voice profiles unless -RemoveUserData is specified.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = "$env:LOCALAPPDATA\DOpusWhisper",
    [switch]$RemoveUserData
)

$ErrorActionPreference = "Stop"

# Stop running sidecar if open
Get-Process -Name "DOpusWhisper.App" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

# Remove DOpus script add-in
$ospPath = Join-Path $env:APPDATA "GPSoftware\Directory Opus\Script AddIns\DOpusWhisper.osp"
if (Test-Path $ospPath) {
    Remove-Item $ospPath -Force
    Write-Host "[OK] Removed $ospPath" -ForegroundColor Green
}

if (Test-Path $InstallDir) {
    if ($RemoveUserData) {
        Remove-Item $InstallDir -Recurse -Force
        Write-Host "[OK] Removed $InstallDir including settings, profiles, and diarization models." -ForegroundColor Green
    } else {
        $preserve = @("settings.json", "queue.json", "profiles.json", "models")
        Get-ChildItem -Path $InstallDir | Where-Object { $preserve -notcontains $_.Name } | Remove-Item -Recurse -Force
        Write-Host "[OK] Removed binaries from $InstallDir (preserved settings.json, queue.json, profiles.json, models)." -ForegroundColor Green
    }
}

Write-Host "Uninstall complete." -ForegroundColor Green
