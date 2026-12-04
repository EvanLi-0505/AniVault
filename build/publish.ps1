<#
    Publishes AniVault as a portable, self-contained Windows x64 build.
    Packages are archived under ../AniVault-Backup/V<version> locally.

    Usage (from the repo root, PowerShell 7):
        pwsh build/publish.ps1
        pwsh build/publish.ps1 -Configuration Release

    Output:
        dist/AniVault-<version>-win-x64-portable/AniVault/AniVault.exe
        ../AniVault-Backup/V<version>/AniVault-<version>-win-x64-portable.zip

    -ReleaseOutput places the ZIP and checksums in dist/ for the release workflow.
#>

[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$ReleaseOutput
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'package-layout.ps1')
$repoRoot = $script:AniVaultRepoRoot
$project  = Join-Path $repoRoot 'src/AniVault/AniVault.csproj'
$distDir  = $script:AniVaultDist
$artifacts = Join-Path $repoRoot 'artifacts'
$stagingRoot = Join-Path $artifacts 'publish'
$payload = Join-Path $stagingRoot 'AniVault'

$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if ($dotnetCmd) { $dotnet = $dotnetCmd.Source } else { $dotnet = 'C:\Program Files\dotnet\dotnet.exe' }

$version = Get-AniVaultBuildVersion
$name = "AniVault-$version-win-x64-portable"
$packageDir = Get-AniVaultPackageDirectory -Version $version -ReleaseOutput:$ReleaseOutput
Write-Host "AniVault $version  ($Configuration)  ->  $name" -ForegroundColor Cyan

# Clean previous output for this run.
Assert-AniVaultPath -Path $artifacts -Parent $repoRoot
Assert-AniVaultPath -Path $distDir -Parent $repoRoot
Assert-AniVaultPath -Path $stagingRoot -Parent $artifacts -CheckTree
if (Test-Path -LiteralPath $stagingRoot) {
    if (Get-ChildItem -LiteralPath $stagingRoot -Recurse -Force -File |
            Where-Object { $_.Name -eq 'anivault.config.json' -or $_.Extension -eq '.db' } | Select-Object -First 1) {
        throw "The publish staging directory contains AniVault user data: $stagingRoot"
    }
    Remove-Item -LiteralPath $stagingRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $payload | Out-Null
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

& $dotnet publish $project `
    -c $Configuration `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $payload
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

$exe = Join-Path $payload 'AniVault.exe'
if (-not (Test-Path $exe)) { throw "Expected $exe was not produced." }
$playerFiles = 'LibVLCSharp.dll', 'LibVLCSharp.WPF.dll', 'libvlc'
foreach ($item in $playerFiles + 'libvlc/win-x64/libvlc.dll' + 'libvlc/win-x64/plugins') {
    if (-not (Test-Path -LiteralPath (Join-Path $payload $item))) {
        throw "Missing playback component in publish output: $item"
    }
}
$notices = 'THIRD-PARTY-NOTICES.txt', 'LGPL-2.1.txt'
foreach ($item in $notices) {
    Copy-Item -LiteralPath (Join-Path $repoRoot "licenses/$item") -Destination $payload
}

# One README for both distributions (make-installer.ps1 picks it up from artifacts/publish).
$readme = Join-Path $payload 'README.txt'
@"
AniVault $version
==================================

Getting started
  * Portable ZIP: extract this folder anywhere (a normal folder, a USB drive, ...) and
    double-click AniVault.exe.
  * Installer: AniVault.exe is already in place - start it from the Start menu.

On first run, choose where your library data (database, artwork, backups) should live.
Pick a folder you can write to, e.g. D:\AniVaultData.

No .NET runtime is required.
Keep the libvlc folder and LibVLCSharp DLLs next to AniVault.exe for in-app playback.

Moving to another PC
  Copy your data folder across, put AniVault on the new PC, and on first run point it at
  the copied data folder - or use Settings > Backup & data > Restore from backup.

Removing AniVault
  There is no uninstaller and nothing is installed outside this folder. Delete this folder
  (plus the Start-menu / desktop shortcut if you used the installer) and the app is gone.
  Your library data folder is separate and is never deleted for you - remove it yourself
  only if you really want to erase your library.
"@ | Set-Content -Encoding UTF8 $readme

Add-Content -LiteralPath $readme -Encoding UTF8 -Value (
    [Environment]::NewLine + (Get-Content -LiteralPath (Join-Path $repoRoot 'LICENSE') -Raw))

$temporaryZip = Join-Path $stagingRoot "$name.zip"
Compress-Archive -LiteralPath $payload -DestinationPath $temporaryZip -CompressionLevel Optimal

if (!$ReleaseOutput) {
    & (Join-Path $PSScriptRoot 'archive-dist.ps1')
}
Move-AniVaultPackage -Source $temporaryZip -Directory $packageDir
if ($ReleaseOutput) {
    Write-AniVaultReleaseChecksums -Directory $packageDir
}

$outerDir = Join-Path $distDir $name
$portableDir = Join-Path $outerDir 'AniVault'
Assert-AniVaultPath -Path $outerDir -Parent $distDir
Assert-AniVaultPath -Path $portableDir -Parent $outerDir -CheckTree
if (Get-Process -Name 'AniVault' -ErrorAction SilentlyContinue | Where-Object {
        $_.Path -and $_.Path.StartsWith($portableDir + '\', [StringComparison]::OrdinalIgnoreCase)
    } | Select-Object -First 1) {
    throw "The ZIP was archived. Close AniVault in $portableDir before refreshing the expanded copy."
}
New-Item -ItemType Directory -Force -Path $portableDir | Out-Null
# Copy only package files. A portable instance may already have a local data directory and config.
foreach ($item in @('AniVault.exe', 'README.txt') + $playerFiles + $notices) {
    Copy-Item -LiteralPath (Join-Path $payload $item) -Destination $portableDir -Recurse -Force
}

$exeInfo = Get-Item (Join-Path $portableDir 'AniVault.exe')
Write-Host ""
Write-Host "AniVault.exe : $([Math]::Round($exeInfo.Length / 1MB, 1)) MB" -ForegroundColor Green
Write-Host "ZIP          : $(Join-Path $packageDir "$name.zip")" -ForegroundColor Green
if ($ReleaseOutput) {
    Write-Host "Checksums    : $(Join-Path $packageDir 'SHA256SUMS.txt')" -ForegroundColor Green
}
