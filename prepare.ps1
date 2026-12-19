param([string]$Assets)
$ErrorActionPreference = 'Stop'
$dest = "$PSScriptRoot\deps"
$koe = "$PSScriptRoot\..\KoeType"
$files = @{}
$models = Get-Content -Raw -LiteralPath "$koe\spelling\assets.json" | ConvertFrom-Json -AsHashtable
foreach ($name in $models.Keys) { $files["models\$name"] = $models[$name] }
$license = Import-Csv -LiteralPath "$koe\models.csv" | Where-Object path -eq 'licenses/mmBERT-MIT.txt'
$files['licenses\mmBERT-MIT.txt'] = $license.sha256
if (!$Assets) {
    foreach ($relative in $files.Keys) {
        $file = Join-Path $dest $relative
        $existing = "$koe\app\$relative"
        if (!(Test-Path -LiteralPath $file) -and (Test-Path -LiteralPath $existing) -and
                (Get-FileHash -LiteralPath $existing).Hash -eq $files[$relative]) {
            New-Item -Type Directory (Split-Path $file) -Force | Out-Null
            New-Item -ItemType HardLink -Path $file -Target $existing | Out-Null
        }
    }
}
if ($Assets) {
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $Assets).Path)
    try {
        $prefix = if ($zip.GetEntry('HamType/app/models/mmbert.onnx')) { 'HamType/app/' }
            elseif ($zip.GetEntry('HamType-KoeType/app/models/mmbert.onnx')) { 'HamType-KoeType/app/' }
            else { '' }
        foreach ($relative in $files.Keys) {
            $file = Join-Path $dest $relative
            New-Item -Type Directory (Split-Path $file) -Force | Out-Null
            $entry = $zip.GetEntry($prefix + $relative.Replace('\','/'))
            if (!$entry) { throw "Missing resource in ZIP: $relative" }
            if ((Test-Path -LiteralPath $file) -and (Get-FileHash -LiteralPath $file).Hash -eq $files[$relative]) { continue }
            $stage = "$file.$([guid]::NewGuid()).tmp"
            try {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$stage)
                if ((Get-FileHash -LiteralPath $stage).Hash -ne $files[$relative]) { throw "Invalid model asset: $relative" }
                [IO.File]::Move($stage,$file,$true)
            } finally { if (Test-Path $stage) { Remove-Item -LiteralPath $stage } }
        }
    } finally { $zip.Dispose() }
}
foreach ($relative in ($files.Keys | Sort-Object)) {
    $file = Join-Path $dest $relative
    if (!(Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file).Hash -ne $files[$relative]) {
        throw "Missing or incompatible dependency: $relative. Use -Assets <HamType ZIP>."
    }
    $relative
}
