param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Revision,
    [string]$InputJson
)

$ErrorActionPreference = 'Stop'
$source = "https://raw.githubusercontent.com/bangumi-data/bangumi-data/$Revision/dist/data.json"
$raw = if ($InputJson) { Get-Content -LiteralPath $InputJson -Raw -Encoding UTF8 } else {
    (Invoke-WebRequest -Uri $source -TimeoutSec 60).Content
}
$data = $raw | ConvertFrom-Json -AsHashtable
$entries = foreach ($item in $data.items) {
    if ($item.type -notin @('tv', 'web', 'ova') -or !$item.title) { continue }

    $sites = @($item.sites | Where-Object { $_.site -match '^bilibili($|_)' -and $_.id -match '^[1-9][0-9]*$' })
    $preferred = @($sites | Where-Object site -eq 'bilibili')
    if ($preferred.Count) { $sites = $preferred }
    $ids = @($sites.id | Sort-Object -Unique)
    if (!$ids.Count) { continue }

    $titles = @($item.title)
    foreach ($locale in @('zh-Hans', 'zh-Hant', 'en', 'ja')) {
        if ($item.titleTranslate) { $titles += @($item.titleTranslate[$locale]) }
    }
    foreach ($id in $ids) {
        [ordered]@{
            MediaId = [long]$id
            Titles = @($titles | Where-Object { $_ } | Select-Object -Unique)
        }
    }
}
$json = [ordered]@{ Source = $source; Entries = @($entries) } | ConvertTo-Json -Depth 6 -Compress
$path = Join-Path $PSScriptRoot '../src/AniVault/Resources/bilibili-anime-catalog.json.gz'
$file = [IO.File]::Create($path)
try {
    $gzip = [IO.Compression.GZipStream]::new($file, [IO.Compression.CompressionLevel]::SmallestSize)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($json)
        $gzip.Write($bytes, 0, $bytes.Length)
    } finally { $gzip.Dispose() }
} finally { $file.Dispose() }
Write-Output "Bundled $($entries.Count) Bilibili title mappings."
