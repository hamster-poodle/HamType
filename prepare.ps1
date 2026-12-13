param([string]$Assets)
$ErrorActionPreference = 'Stop'
$dest = "$PSScriptRoot\deps"
$files = @{
    'models\mmbert.onnx' = '4B1A314180B1077DE39B0823B5557A1EA0F284C8EAA5D762D53036ADE17F08FE'
    'models\mmbert.bpe' = '5D1C4CD3E6AF9E25397C394DB2D8349F7BD80FD3BC0B5D76FACA1F375F7B0D99'
    'licenses\mmBERT-MIT.txt' = '6ECE9B1D32C0963E36AC7CE8615285D3130F8ACE2E596D4EE6FA3E74257103A6'
}
if ($Assets) {
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $Assets).Path)
    try {
        $prefix = if ($zip.GetEntry('HamType/app/models/mmbert.onnx')) { 'HamType/app/' } else { '' }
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
