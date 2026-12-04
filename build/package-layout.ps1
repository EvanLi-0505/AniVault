$script:AniVaultRepoRoot = (Resolve-Path -LiteralPath (Split-Path -Parent $PSScriptRoot)).Path
$script:AniVaultDist = Join-Path $script:AniVaultRepoRoot 'dist'
$script:AniVaultArchive = Join-Path (Split-Path -Parent $script:AniVaultRepoRoot) 'AniVault-Backup'
$script:AniVaultVersionPattern = '\d+\.\d+\.\d+(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?'
$script:AniVaultPackagePattern = "^AniVault-(?<version>$script:AniVaultVersionPattern)-(?:win-x64-portable\.zip|Setup\.exe)$"

function Get-AniVaultBuildVersion {
    $project = Join-Path $script:AniVaultRepoRoot 'src/AniVault/AniVault.csproj'
    $version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version |
        Where-Object { $_ } | Select-Object -First 1
    $version = "$version".Trim()
    if ($version -notmatch "^$script:AniVaultVersionPattern$") {
        throw "Invalid AniVault project version: $version"
    }
    return $version
}

function Assert-AniVaultPath {
    param([string]$Path, [string]$Parent, [switch]$CheckTree)

    $fullPath = [IO.Path]::GetFullPath($Path)
    $fullParent = [IO.Path]::GetFullPath($Parent)
    if ((Split-Path -Parent $fullPath) -ne $fullParent) {
        throw "Packaging path is outside its expected parent: $Path"
    }
    foreach ($candidate in @($fullParent, $fullPath)) {
        if (Test-Path -LiteralPath $candidate) {
            $item = Get-Item -LiteralPath $candidate -Force
            if ($item.FullName -ne $candidate -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Packaging path is a link or resolves unexpectedly: $candidate"
            }
        }
    }
    if ($CheckTree -and (Test-Path -LiteralPath $fullPath -PathType Container) -and
        (Get-ChildItem -LiteralPath $fullPath -Force -Recurse -Attributes ReparsePoint | Select-Object -First 1)) {
        throw "Packaging directory contains a link: $fullPath"
    }
}

function Get-AniVaultPackageDirectory {
    param([string]$Version, [switch]$ReleaseOutput)

    if ($ReleaseOutput) {
        Assert-AniVaultPath -Path $script:AniVaultDist -Parent $script:AniVaultRepoRoot
        return $script:AniVaultDist
    }
    Assert-AniVaultPath -Path $script:AniVaultArchive -Parent (Split-Path -Parent $script:AniVaultRepoRoot)
    $versionDir = Join-Path $script:AniVaultArchive "V$Version"
    Assert-AniVaultPath -Path $versionDir -Parent $script:AniVaultArchive
    return $versionDir
}

function Write-AniVaultReleaseChecksums {
    param([string]$Directory)

    $sums = Join-Path $Directory 'SHA256SUMS.txt'
    Assert-AniVaultPath -Path $sums -Parent $Directory
    $packages = @(Get-ChildItem -LiteralPath $Directory -File |
        Where-Object { $_.Name -match $script:AniVaultPackagePattern } | Sort-Object Name)
    if ($packages.Count -eq 0) {
        if (Test-Path -LiteralPath $sums -PathType Leaf) { Remove-Item -LiteralPath $sums }
        return
    }
    $checksums = foreach ($package in $packages) {
        Assert-AniVaultPath -Path $package.FullName -Parent $Directory
        '{0}  {1}' -f (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash, $package.Name
    }
    Set-Content -LiteralPath $sums -Encoding ASCII -Value $checksums
}

function Test-AniVaultPackageEqual {
    param([string]$Source, [string]$Target)

    $left = $null
    $right = $null
    try {
        $left = [IO.BinaryReader]::new([IO.File]::OpenRead($Source))
        $right = [IO.BinaryReader]::new([IO.File]::OpenRead($Target))
        if ($left.BaseStream.Length -ne $right.BaseStream.Length) { return $false }
        while ($left.BaseStream.Position -lt $left.BaseStream.Length) {
            $leftBytes = $left.ReadBytes(128KB)
            $rightBytes = $right.ReadBytes(128KB)
            if (![Linq.Enumerable]::SequenceEqual[byte]($leftBytes, $rightBytes)) { return $false }
        }
        return $true
    } finally {
        if ($null -ne $right) { $right.Dispose() }
        if ($null -ne $left) { $left.Dispose() }
    }
}

function Move-AniVaultPackage {
    param([string]$Source, [string]$Directory)

    $name = Split-Path -Leaf $Source
    if ($name -notmatch $script:AniVaultPackagePattern) {
        throw "Unrecognized AniVault package: $name"
    }
    Assert-AniVaultPath -Path $Source -Parent (Split-Path -Parent $Source)
    $target = Join-Path $Directory $name
    Assert-AniVaultPath -Path $target -Parent $Directory
    New-Item -ItemType Directory -Path $Directory -Force | Out-Null
    if (!(Test-Path -LiteralPath $target)) {
        [IO.File]::Move($Source, $target)
        return
    }

    if (Test-AniVaultPackageEqual -Source $Source -Target $target) {
        Remove-Item -LiteralPath $Source
        return
    }

    # A second build can have the same version number. Retain the earlier bytes as well.
    $history = Join-Path $Directory 'PreviousBuilds'
    Assert-AniVaultPath -Path $history -Parent $Directory
    $previous = Join-Path $history "$(Get-Date -Format 'yyyyMMdd-HHmmss')-$([guid]::NewGuid().ToString('N'))"
    Assert-AniVaultPath -Path $previous -Parent $history
    New-Item -ItemType Directory -Path $previous -Force | Out-Null
    $saved = Join-Path $previous $name
    Assert-AniVaultPath -Path $saved -Parent $previous
    [IO.File]::Replace($Source, $target, $saved)
}
