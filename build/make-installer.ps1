<#
    Builds the optional Windows installer with Inno Setup.
    Locally it goes to ../AniVault-Backup/V<version>. Pass -ReleaseOutput for dist/.

    Prerequisites:
      * build/publish.ps1 has been run (needs the application and player in artifacts/publish)
      * Inno Setup 6 is installed. If ISCC.exe is not found this script tries:
            winget install --id JRSoftware.InnoSetup -e

    Usage (repo root):
        pwsh build/make-installer.ps1
#>

[CmdletBinding()]
param([switch]$ReleaseOutput)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'package-layout.ps1')
$repoRoot = $script:AniVaultRepoRoot
$iss      = Join-Path $repoRoot 'build/installer/AniVault.iss'
$artifacts = Join-Path $repoRoot 'artifacts'
$publishStage = Join-Path $artifacts 'publish'
$publishedRoot = Join-Path $publishStage 'AniVault'
$publishedExe = Join-Path $publishedRoot 'AniVault.exe'
$publishedReadme = Join-Path $publishedRoot 'README.txt'
$version = Get-AniVaultBuildVersion
$packageDir = Get-AniVaultPackageDirectory -Version $version -ReleaseOutput:$ReleaseOutput

Assert-AniVaultPath -Path $artifacts -Parent $repoRoot
Assert-AniVaultPath -Path $publishStage -Parent $artifacts
Assert-AniVaultPath -Path $publishedRoot -Parent $publishStage -CheckTree
if (!(Test-Path -LiteralPath $publishedExe -PathType Leaf) -or !(Test-Path -LiteralPath $publishedReadme -PathType Leaf)) {
    throw "The staged AniVault executable or README is missing. Run build/publish.ps1 first."
}

$publishedVersion = ((Get-Item -LiteralPath $publishedExe).VersionInfo.ProductVersion -split '\+', 2)[0].Trim()
if ($publishedVersion -ne $version) {
    throw "The staged payload is $publishedVersion, but the project is $version. Run build/publish.ps1 first."
}

function Find-Iscc {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) { if ($c -and (Test-Path $c)) { return $c } }
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$iscc = Find-Iscc
if (-not $iscc) {
    Write-Host "Inno Setup not found - installing via winget..." -ForegroundColor Yellow
    winget install --id JRSoftware.InnoSetup -e --accept-source-agreements --accept-package-agreements --disable-interactivity
    $iscc = Find-Iscc
}
if (-not $iscc) { throw "Could not locate ISCC.exe (Inno Setup compiler)." }

Write-Host "AniVault $version  ->  installer" -ForegroundColor Cyan
Write-Host "ISCC: $iscc"

$installerStage = Join-Path $publishStage "installer-$([guid]::NewGuid().ToString('N'))"
Assert-AniVaultPath -Path $installerStage -Parent $publishStage
New-Item -ItemType Directory -Path $installerStage | Out-Null

& $iscc `
    "/DAppVersion=$version" `
    "/DSourceExe=$publishedExe" `
    "/DSourceReadme=$publishedReadme" `
    "/DSourcePlayer=$publishedRoot" `
    "/DOutputDir=$installerStage" `
    $iss
if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)." }

$setupName = "AniVault-$version-Setup.exe"
$temporarySetup = Join-Path $installerStage $setupName
if (!(Test-Path -LiteralPath $temporarySetup -PathType Leaf)) {
    throw "Expected installer was not produced: $temporarySetup"
}
Move-AniVaultPackage -Source $temporarySetup -Directory $packageDir
if ($ReleaseOutput) {
    Write-AniVaultReleaseChecksums -Directory $packageDir
}
if (!(Get-ChildItem -LiteralPath $installerStage -Force | Select-Object -First 1)) {
    Remove-Item -LiteralPath $installerStage
}
$setup = Join-Path $packageDir $setupName
$mb = [Math]::Round((Get-Item -LiteralPath $setup).Length / 1MB, 1)
Write-Host "Installer: $setup ($mb MB)" -ForegroundColor Green
if ($ReleaseOutput) {
    Write-Host "Checksums: $(Join-Path $packageDir 'SHA256SUMS.txt')" -ForegroundColor Green
}
