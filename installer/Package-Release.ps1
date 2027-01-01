<#
.SYNOPSIS
  Publishes win-x64 binaries, builds DOpusWhisper.osp, and zips a distributable Windows package.
#>
[CmdletBinding()]
param(
    [switch]$SelfContained,
    [string]$OutputRoot = ""
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $scriptDir
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $repoRoot "dist"
}

$publishDir = Join-Path $OutputRoot "DOpusWhisper-win-x64"
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

$scFlag = if ($SelfContained) { "true" } else { "false" }
dotnet publish (Join-Path $repoRoot "src\DOpusWhisper.App\DOpusWhisper.App.csproj") `
    -c Release -r win-x64 --self-contained $scFlag -o $publishDir

# Bundle DOpus files & installer scripts
$dopusOut = Join-Path $publishDir "dopus"
New-Item -ItemType Directory -Path $dopusOut -Force | Out-Null
Copy-Item (Join-Path $repoRoot "dopus\*") $dopusOut -Force

Copy-Item (Join-Path $scriptDir "Install-DOpusWhisper.ps1") $publishDir -Force
Copy-Item (Join-Path $scriptDir "Uninstall-DOpusWhisper.ps1") $publishDir -Force
Copy-Item (Join-Path $repoRoot "README.md") $publishDir -Force

# Build .osp (ZIP containing DOpusWhisper.js)
$ospPath = Join-Path $dopusOut "DOpusWhisper.osp"
if (Test-Path $ospPath) { Remove-Item $ospPath -Force }
Compress-Archive -Path (Join-Path $repoRoot "dopus\DOpusWhisper.js") -DestinationPath (Join-Path $dopusOut "DOpusWhisper.zip") -Force
Move-Item (Join-Path $dopusOut "DOpusWhisper.zip") $ospPath -Force

# Build final release zip
$zipName = if ($SelfContained) { "DOpusWhisper-win-x64-selfcontained.zip" } else { "DOpusWhisper-win-x64.zip" }
$zipPath = Join-Path $OutputRoot $zipName
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -Force

Write-Host "[OK] Packaged release: $zipPath" -ForegroundColor Green
