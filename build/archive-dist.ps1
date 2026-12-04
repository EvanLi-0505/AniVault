<#
    Moves versioned release packages and older expanded builds out of local dist/.
    The current version's expanded build stays where it is.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'package-layout.ps1')

function Test-InFolder {
    param([string]$Path, [string]$Folder)
    if (!$Path -or ![IO.Path]::IsPathFullyQualified($Path)) { return $false }
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
    return $full -eq $Folder -or $full.StartsWith($Folder + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

function Move-OldPortableBuild {
    param([string]$Source, [string]$Destination, [array]$Configs)

    $versionDir = Split-Path -Parent $Destination
    Assert-AniVaultPath -Path $Source -Parent $script:AniVaultDist -CheckTree
    Assert-AniVaultPath -Path $Destination -Parent $versionDir
    if (@(Get-Process -Name 'AniVault' -ErrorAction SilentlyContinue |
            Where-Object { Test-InFolder -Path $_.Path -Folder $Source }).Count -gt 0) {
        Write-Warning "An older build is still running. Kept its directory in dist: $Source"
        return
    }
    if ($Configs | Where-Object {
            !(Test-InFolder -Path $_.File -Folder $Source) -and
            (Test-InFolder -Path $_.Config.DataDirectory -Folder $Source)
        } | Select-Object -First 1) {
        Write-Warning "Another AniVault configuration uses the library inside this folder. Kept it in place: $Source"
        return
    }

    New-Item -ItemType Directory -Path $versionDir -Force | Out-Null
    Move-Item -LiteralPath $Source -Destination $Destination
    $updated = @()
    try {
        foreach ($entry in $Configs | Where-Object {
                (Test-InFolder -Path $_.File -Folder $Source) -and
                (Test-InFolder -Path $_.Config.DataDirectory -Folder $Source)
            }) {
            $file = Join-Path $Destination ([IO.Path]::GetRelativePath($Source, $entry.File))
            $data = Join-Path $Destination ([IO.Path]::GetRelativePath($Source, $entry.Config.DataDirectory))
            $entry.Config.DataDirectory = [IO.Path]::GetFullPath($data)
            $temp = "$file.archive-$([guid]::NewGuid().ToString('N')).tmp"
            $original = "$file.before-archive-$([guid]::NewGuid().ToString('N')).bak"
            $entry.Config | ConvertTo-Json -Depth 32 | Set-Content -LiteralPath $temp -Encoding UTF8
            [IO.File]::Replace($temp, $file, $original)
            $updated += [pscustomobject]@{ File = $file; Original = $original }
        }
    } catch {
        foreach ($item in $updated) {
            Copy-Item -LiteralPath $item.Original -Destination $item.File -Force
        }
        Assert-AniVaultPath -Path $Destination -Parent $versionDir -CheckTree
        Assert-AniVaultPath -Path $Source -Parent $script:AniVaultDist
        Move-Item -LiteralPath $Destination -Destination $Source
        throw
    }
    Write-Host "Archived expanded build: $Destination"
}

$version = Get-AniVaultBuildVersion
Assert-AniVaultPath -Path $script:AniVaultDist -Parent $script:AniVaultRepoRoot
if (!(Test-Path -LiteralPath $script:AniVaultDist -PathType Container)) { return }

foreach ($package in Get-ChildItem -LiteralPath $script:AniVaultDist -File) {
    if ($package.Name -match $script:AniVaultPackagePattern) {
        $directory = Get-AniVaultPackageDirectory -Version $Matches.version
        Move-AniVaultPackage -Source $package.FullName -Directory $directory
        Write-Host "Archived package: $(Join-Path $directory $package.Name)"
    }
}
$releaseChecksums = Join-Path $script:AniVaultDist 'SHA256SUMS.txt'
Assert-AniVaultPath -Path $releaseChecksums -Parent $script:AniVaultDist
if (Test-Path -LiteralPath $releaseChecksums -PathType Leaf) {
    Remove-Item -LiteralPath $releaseChecksums
}

$portablePattern = "^AniVault-(?<version>$script:AniVaultVersionPattern)-win-x64-portable$"
$builds = @(Get-ChildItem -LiteralPath $script:AniVaultDist -Directory |
    Where-Object { $_.Name -match $portablePattern })
$configs = @(
    foreach ($build in $builds) {
        Assert-AniVaultPath -Path $build.FullName -Parent $script:AniVaultDist -CheckTree
        Get-ChildItem -LiteralPath $build.FullName -Filter 'anivault.config.json' -File -Recurse -Force |
            ForEach-Object {
                [pscustomobject]@{ File = $_.FullName; Config = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json }
            }
    }
    $fallback = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'AniVault/bootstrap.json'
    if (Test-Path -LiteralPath $fallback -PathType Leaf) {
        [pscustomobject]@{ File = $fallback; Config = Get-Content -LiteralPath $fallback -Raw | ConvertFrom-Json }
    }
)
foreach ($build in $builds) {
    if ($build.Name -match $portablePattern -and $Matches.version -ne $version) {
        $directory = Get-AniVaultPackageDirectory -Version $Matches.version
        $destination = Join-Path $directory $build.Name
        if (Test-Path -LiteralPath $destination) {
            $destination = "$destination-archived-$([guid]::NewGuid().ToString('N'))"
        }
        Move-OldPortableBuild -Source $build.FullName -Destination $destination -Configs $configs
    }
}
