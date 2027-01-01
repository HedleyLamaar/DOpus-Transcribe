<#
.SYNOPSIS
  Installs DOpusWhisper (native .NET 8 WPF sidecar + Directory Opus 13 script add-in)
  into %LOCALAPPDATA%\DOpusWhisper with prerequisite checks and pre-seeded config.
#>
[CmdletBinding()]
param(
    [string]$SourceDir = "",
    [string]$InstallDir = "$env:LOCALAPPDATA\DOpusWhisper",
    [string]$WhisperCliPath = "C:\Program Files\whisper\whisper-cli.exe",
    [string]$WhisperModelsDir = "C:\Program Files\whisper\models",
    [string]$SelectedModel = "C:\Program Files\whisper\models\ggml-large-v3-turbo-q5_0.bin",
    [switch]$DownloadDiarizationModels,
    [switch]$ForceOverwriteSettings
)

$ErrorActionPreference = "Stop"

Write-Host "=== DOpusWhisper Installer ===" -ForegroundColor Cyan

# 1. Prerequisite Checks
function Test-DotNet8Desktop {
    try {
        $runtimes = & dotnet --list-runtimes 2>$null
        return ($runtimes | Select-String -Pattern "Microsoft\.WindowsDesktop\.App\s+8\." -Quiet)
    } catch {
        return $false
    }
}

$hasNet8 = Test-DotNet8Desktop
if ($hasNet8) {
    Write-Host "[OK] .NET 8 Desktop Runtime detected." -ForegroundColor Green
} else {
    Write-Host "[WARN] .NET 8 Desktop Runtime not found!" -ForegroundColor Yellow
    Write-Host "       Install it via: winget install Microsoft.DotNet.DesktopRuntime.8" -ForegroundColor Yellow
}

if (Get-Command python -ErrorAction SilentlyContinue) {
    $pyVer = & python --version 2>&1
    Write-Host "[OK] Python detected ($pyVer) - optional, not required at runtime." -ForegroundColor Green
} else {
    Write-Host "[INFO] Python not found (not required - diarization runs natively via sherpa-onnx)." -ForegroundColor Gray
}

if (Test-Path $WhisperCliPath) {
    Write-Host "[OK] whisper-cli.exe found at $WhisperCliPath" -ForegroundColor Green
} else {
    Write-Host "[WARN] whisper-cli.exe not found at $WhisperCliPath - configure path in Settings." -ForegroundColor Yellow
}

if (Test-Path $SelectedModel) {
    Write-Host "[OK] Whisper model found at $SelectedModel" -ForegroundColor Green
} else {
    Write-Host "[WARN] Model not found at $SelectedModel - select a model in Settings." -ForegroundColor Yellow
}

$ffmpegCmd = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
if ($ffmpegCmd) {
    Write-Host "[OK] FFmpeg detected at $($ffmpegCmd.Source) (extended formats unlocked)." -ForegroundColor Green
} else {
    Write-Host "[INFO] FFmpeg not installed - native formats active (.wav, .mp3, .flac, .ogg)." -ForegroundColor Gray
}

$dopusAddIns = Join-Path $env:APPDATA "GPSoftware\Directory Opus\Script AddIns"
if (-not (Test-Path $dopusAddIns)) {
    New-Item -ItemType Directory -Path $dopusAddIns -Force | Out-Null
    Write-Host "[INFO] Created DOpus Script AddIns folder: $dopusAddIns" -ForegroundColor Gray
} else {
    Write-Host "[OK] Directory Opus Script AddIns folder found." -ForegroundColor Green
}

# 2. Locate Payload
if ([string]::IsNullOrWhiteSpace($SourceDir)) {
    $scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
    $distCandidate = Join-Path (Split-Path -Parent $scriptRoot) "dist\DOpusWhisper-win-x64"
    if (Test-Path (Join-Path $distCandidate "DOpusWhisper.App.exe")) {
        $SourceDir = $distCandidate
    } elseif (Test-Path (Join-Path $scriptRoot "DOpusWhisper.App.exe")) {
        $SourceDir = $scriptRoot
    } else {
        throw "Could not find published DOpusWhisper.App.exe. Pass -SourceDir or run Package-Release.ps1 first."
    }
}

# 3. Copy Sidecar Binaries (never writes to C:\Program Files\whisper)
Write-Host "Installing sidecar app to $InstallDir ..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
Copy-Item -Path (Join-Path $SourceDir "*") -Destination $InstallDir -Recurse -Force

# 4. Install Directory Opus 13 Script Add-in (.osp)
$scriptRoot2 = Split-Path -Parent $MyInvocation.MyCommand.Path
$ospCandidates = @(
    (Join-Path $scriptRoot2 "DOpusWhisper.osp"),
    (Join-Path (Split-Path -Parent $scriptRoot2) "dopus\DOpusWhisper.osp"),
    (Join-Path $SourceDir "dopus\DOpusWhisper.osp")
)
$ospPath = $ospCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if ($ospPath) {
    Copy-Item -Path $ospPath -Destination (Join-Path $dopusAddIns "DOpusWhisper.osp") -Force
    Write-Host "[OK] Installed DOpusWhisper.osp to $dopusAddIns" -ForegroundColor Green
} else {
    Write-Host "[WARN] DOpusWhisper.osp not found alongside installer." -ForegroundColor Yellow
}

# 5. Pre-seed settings.json if absent
$settingsPath = Join-Path $InstallDir "settings.json"
if (-not (Test-Path $settingsPath) -or $ForceOverwriteSettings) {
    $settings = [ordered]@{
        whisperCliPath = $WhisperCliPath
        whisperServerPath = Join-Path (Split-Path -Parent $WhisperCliPath) "whisper-server.exe"
        modelsDirectory = $WhisperModelsDir
        selectedModelPath = $SelectedModel
        language = "en"
        autoSaveSameFolder = $true
        autoSaveDefaultFolder = $false
        conflictResolution = "AutoNewTimestamp"
        outputFormats = "Txt"
        enableDiarization = $true
        restorePreviousPaneOnClose = $true
    }
    $settings | ConvertTo-Json -Depth 5 | Set-Content -Path $settingsPath -Encoding UTF8
    Write-Host "[OK] Pre-seeded default settings at $settingsPath" -ForegroundColor Green
}

# 6. Optional Sherpa-ONNX Diarization Model Download (~33 MB)
if ($DownloadDiarizationModels) {
    $modelsDir = Join-Path $InstallDir "models"
    $segDir = Join-Path $modelsDir "pyannote-segmentation-3-0"
    New-Item -ItemType Directory -Path $segDir -Force | Out-Null

    $segTarget = Join-Path $segDir "model.onnx"
    if (-not (Test-Path $segTarget)) {
        $tmpArchive = Join-Path $env:TEMP "sherpa-seg.tar.bz2"
        Write-Host "Downloading pyannote segmentation model (~7 MB)..." -ForegroundColor Cyan
        Invoke-WebRequest -Uri "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-segmentation-models/sherpa-onnx-pyannote-segmentation-3-0.tar.bz2" -OutFile $tmpArchive
        & tar -xjf $tmpArchive -C $modelsDir
        Remove-Item $tmpArchive -Force -ErrorAction SilentlyContinue
        if (Test-Path (Join-Path $modelsDir "sherpa-onnx-pyannote-segmentation-3-0\model.onnx")) {
            Move-Item (Join-Path $modelsDir "sherpa-onnx-pyannote-segmentation-3-0\model.onnx") $segTarget -Force
        }
    }

    $embTarget = Join-Path $modelsDir "wespeaker_en_voxceleb_resnet34_LM.onnx"
    if (-not (Test-Path $embTarget)) {
        Write-Host "Downloading WeSpeaker embedding model (~26 MB)..." -ForegroundColor Cyan
        Invoke-WebRequest -Uri "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/wespeaker_en_voxceleb_resnet34_LM.onnx" -OutFile $embTarget
    }
    Write-Host "[OK] Diarization models installed." -ForegroundColor Green
}

Write-Host ""
Write-Host "Installation complete!" -ForegroundColor Green
Write-Host "Next steps:"
Write-Host "  1. In Directory Opus 13, verify 'DOpus Whisper Transcribe' is enabled under Preferences -> Toolbars -> Scripts."
Write-Host "  2. Drag dopus\DOpusWhisper_Toolbar.dcf onto a toolbar (Customize mode)."
Write-Host "  3. Follow dopus\ContextMenu_Setup.md to bind right-click menu items to .wav, .mp3, .flac, .ogg."
Write-Host "  4. Open Settings (top-right gear) -> Voice Profiles to download diarization models if not passed -DownloadDiarizationModels."
