#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes the ParentalControl projects and builds the Inno Setup installer.
.DESCRIPTION
    1. Publishes ParentalControl.Service and ParentalControl.Admin as self-contained win-x64.
    2. Invokes the Inno Setup compiler to produce ParentalControlSetup.exe.
.PARAMETER InnoSetupPath
    Path to iscc.exe. Defaults to the standard Inno Setup 6 install location.
.PARAMETER Configuration
    Build configuration. Defaults to Release.
#>
param(
    [string]$InnoSetupPath = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    [string]$Configuration = "Release",
    [string]$PfxPath = "$PSScriptRoot\installer\AFPDevs-codesign.pfx",
    # Defaults to the gitignored installer\AFPDevs-codesign.password.local file; signing is skipped without it.
    [string]$PfxPassword = ""
)

$pfxPasswordFile = "$PSScriptRoot\installer\AFPDevs-codesign.password.local"
if (-not $PfxPassword -and (Test-Path $pfxPasswordFile)) {
    $PfxPassword = (Get-Content $pfxPasswordFile -Raw).Trim()
}

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot   = $PSScriptRoot
$srcDir     = Join-Path $repoRoot "src"
$publishDir = Join-Path $repoRoot "publish"
$issFile    = Join-Path $repoRoot "installer\ParentalControl.iss"

# Verify Inno Setup is installed
if (-not (Test-Path $InnoSetupPath)) {
    Write-Error "Inno Setup compiler not found at '$InnoSetupPath'. Install from https://jrsoftware.org/isdownload.php or pass -InnoSetupPath."
    exit 1
}

# Clean previous publish output
if (Test-Path $publishDir) {
    Write-Host "Cleaning previous publish output..." -ForegroundColor Yellow
    Remove-Item $publishDir -Recurse -Force
}

# Publish Service
Write-Host "`n=== Publishing ParentalControl.Service ===" -ForegroundColor Cyan
dotnet publish "$srcDir\ParentalControl.Service\ParentalControl.Service.csproj" `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained true `
    --output "$publishDir\service"

if ($LASTEXITCODE -ne 0) { Write-Error "Service publish failed."; exit 1 }

# Publish Admin
Write-Host "`n=== Publishing ParentalControl.Admin ===" -ForegroundColor Cyan
dotnet publish "$srcDir\ParentalControl.Admin\ParentalControl.Admin.csproj" `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained true `
    --output "$publishDir\admin"

if ($LASTEXITCODE -ne 0) { Write-Error "Admin publish failed."; exit 1 }

# Publish Prompt (extra-time popup) next to the admin app; the service launches it from there
Write-Host "`n=== Publishing ParentalControl.Prompt ===" -ForegroundColor Cyan
dotnet publish "$srcDir\ParentalControl.Prompt\ParentalControl.Prompt.csproj" `
    --configuration $Configuration `
    --runtime win-x64 `
    --self-contained true `
    --output "$publishDir\admin"

if ($LASTEXITCODE -ne 0) { Write-Error "Prompt publish failed."; exit 1 }

# Build Installer
Write-Host "`n=== Building Installer ===" -ForegroundColor Cyan
& $InnoSetupPath $issFile

if ($LASTEXITCODE -ne 0) { Write-Error "Inno Setup compilation failed."; exit 1 }

$outputExe = Join-Path $repoRoot "installer\Output\ParentalControlSetup.exe"

# Sign the installer if a PFX is present
$signtool = "C:\Program Files (x86)\Windows Kits\10\bin\10.0.22621.0\x64\signtool.exe"
if ((Test-Path $PfxPath) -and $PfxPassword -and (Test-Path $signtool)) {
    Write-Host "`n=== Signing Installer ===" -ForegroundColor Cyan
    & $signtool sign /fd SHA256 /f $PfxPath /p $PfxPassword /d "Parental Control" /t http://timestamp.digicert.com $outputExe
    if ($LASTEXITCODE -ne 0) { Write-Warning "Signing failed - installer is unsigned." }
    else { Write-Host "Signed successfully." -ForegroundColor Green }
}

Write-Host "`n=== Build Complete ===" -ForegroundColor Green
Write-Host "Installer: $outputExe"
