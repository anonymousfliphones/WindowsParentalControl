#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes the ParentalControl projects and builds the Inno Setup installer.
.DESCRIPTION
    1. Publishes ParentalControl.Service, .Admin and .Prompt as self-contained win-x64 and win-x86.
    2. Invokes the Inno Setup compiler to produce one universal ParentalControlSetup.exe that installs
       the build matching the PC (64-bit, 32-bit or ARM64 Windows).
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
    [string]$PfxPassword = "",
    # Version (e.g. 1.5.0). Defaults to the latest git tag. The updater compares it with GitHub releases.
    [string]$Version = "",
    # Fail if the installer can't be signed (release builds: unsigned updates are rejected by the updater).
    [switch]$RequireSigning
)

$pfxPasswordFile = "$PSScriptRoot\installer\AFPDevs-codesign.password.local"
if (-not $PfxPassword -and $env:PC_PFX_PASSWORD) { $PfxPassword = $env:PC_PFX_PASSWORD }
if (-not $PfxPassword -and (Test-Path $pfxPasswordFile)) {
    $PfxPassword = (Get-Content $pfxPasswordFile -Raw).Trim()
}

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot   = $PSScriptRoot
$srcDir     = Join-Path $repoRoot "src"
$publishDir = Join-Path $repoRoot "publish"
$issFile    = Join-Path $repoRoot "installer\ParentalControl.iss"

if (-not $Version) {
    $tag = $null
    try { $tag = git -C $repoRoot describe --tags --abbrev=0 2>$null } catch { }
    $Version = if ($tag) { "$tag".TrimStart('v') } else { "1.0.0" }
}
$Version = $Version.TrimStart('v', 'V')
Write-Host "Version: $Version" -ForegroundColor Cyan

# Master code: only installers built here with installer\master-code.local (gitignored) include one.
# The installer writes the code's salted PBKDF2-SHA256 hash to C:\ProgramData\ParentalControl\master.hash
# on the PC (never the code itself). GitHub releases have no master code; updating a PC from one keeps an
# existing master.hash, so only PCs first installed with a master code build have one.
$masterCodeFile = Join-Path $repoRoot "installer\master-code.local"
$masterHashFile = Join-Path $repoRoot "installer\master.hash.local"
$oldGenerated   = Join-Path $srcDir "ParentalControl.Core\Security\MasterCode.Generated.local.cs"
if (Test-Path $oldGenerated) { Remove-Item $oldGenerated }   # the old compiled-in approach
if (Test-Path $masterHashFile) { Remove-Item $masterHashFile }
if (Test-Path $masterCodeFile) {
    $code = [IO.File]::ReadAllText($masterCodeFile).TrimEnd("`r", "`n")
    $salt = New-Object byte[] 16
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($salt)
    $rng.Dispose()
    $iterations = 600000
    $kdf = New-Object Security.Cryptography.Rfc2898DeriveBytes($code, $salt, $iterations, [Security.Cryptography.HashAlgorithmName]::SHA256)
    $masterHash = 'pbkdf2-sha256$' + $iterations + '$' + [Convert]::ToBase64String($salt) + '$' + [Convert]::ToBase64String($kdf.GetBytes(32))
    $kdf.Dispose()
    Remove-Variable code
    [IO.File]::WriteAllText($masterHashFile, $masterHash, (New-Object Text.UTF8Encoding $false))
    Write-Host "Master code: included (the installer writes its hash to the PC)." -ForegroundColor Green
} else {
    Write-Host "No master code: this installer won't add one (PCs that already have one keep it)." -ForegroundColor Yellow
}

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

$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
$canSign = (Test-Path $PfxPath) -and $PfxPassword -and $signtool
if ($RequireSigning -and -not $canSign) {
    Write-Error "Can't sign (-RequireSigning): the PFX, its password or signtool is missing."
    exit 1
}

# One universal installer: it carries both the 64-bit and the 32-bit build and installs the one that
# fits the PC (64-bit and ARM64 Windows 11 -> x64; 32-bit and ARM64 Windows 10 -> x86).
foreach ($arch in @("x64", "x86")) {
    # Service, Admin UI, and the extra-time popup (next to the admin app; the service launches it from there)
    foreach ($project in @(
        @{ Name = "ParentalControl.Service"; Out = "service" },
        @{ Name = "ParentalControl.Admin";   Out = "admin" },
        @{ Name = "ParentalControl.Prompt";  Out = "admin" })) {
        Write-Host "`n=== Publishing $($project.Name) ($arch) ===" -ForegroundColor Cyan
        dotnet publish "$srcDir\$($project.Name)\$($project.Name).csproj" `
            --configuration $Configuration `
            --runtime "win-$arch" `
            --self-contained true `
            -p:Version=$Version `
            --output (Join-Path $publishDir "$arch\$($project.Out)")
        if ($LASTEXITCODE -ne 0) { Write-Error "$($project.Name) ($arch) publish failed."; exit 1 }
    }
}

# Build Installer
Write-Host "`n=== Building Installer ===" -ForegroundColor Cyan
$isccArgs = @("/DMyAppVersion=$Version", "/DPublishRoot=$publishDir")
if (Test-Path $masterHashFile) { $isccArgs += "/DMasterCodeHashFile=$masterHashFile" }
& $InnoSetupPath @isccArgs $issFile
if ($LASTEXITCODE -ne 0) { Write-Error "Inno Setup compilation failed."; exit 1 }

$outputExe = Join-Path $repoRoot "installer\Output\ParentalControlSetup.exe"

# Sign the installer if a PFX is present
if ($canSign) {
    Write-Host "`n=== Signing Installer ===" -ForegroundColor Cyan
    & $signtool sign /fd SHA256 /f $PfxPath /p $PfxPassword /d "Parental Control" /t http://timestamp.digicert.com $outputExe
    if ($LASTEXITCODE -ne 0) {
        if ($RequireSigning) { Write-Error "Signing failed."; exit 1 }
        Write-Warning "Signing failed - installer is unsigned."
    }
    else { Write-Host "Signed successfully." -ForegroundColor Green }
}

Write-Host "`n=== Build Complete ===" -ForegroundColor Green
Write-Host "Installer: $outputExe"
