param([string]$Assets)
$ErrorActionPreference = 'Stop'
$dest = "$PSScriptRoot\deps"
$files = @{
    'models\mmbert.onnx' = '4B1A314180B1077DE39B0823B5557A1EA0F284C8EAA5D762D53036ADE17F08FE'
    'models\mmbert.bpe' = '5D1C4CD3E6AF9E25397C394DB2D8349F7BD80FD3BC0B5D76FACA1F375F7B0D99'
}
$resources = @($files.Keys) + @('licenses\mmBERT-MIT.txt','licenses\onnxruntime-LICENSE',
    'licenses\onnxruntime-ThirdPartyNotices.txt','licenses\netcore-LICENSE.txt',
    'licenses\netcore-THIRD-PARTY-NOTICES.txt','licenses\windowsdesktop-LICENSE.txt')
if ($Assets) {
    # A HamType release ZIP contains all of the model data and notices needed by a new checkout.
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-Path $Assets).Path)
    try {
        foreach ($relative in $resources) {
            $file = Join-Path $dest $relative
            New-Item -Type Directory (Split-Path $file) -Force | Out-Null
            $entry = $zip.GetEntry($relative.Replace('\','/'))
            if (!$entry) { throw "Missing resource in ZIP: $relative" }
            $stage = "$file.$([guid]::NewGuid()).tmp"
            try {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$stage)
                if ($files.ContainsKey($relative) -and (Get-FileHash $stage).Hash -ne $files[$relative]) {
                    throw "Invalid model asset: $relative"
                }
                [IO.File]::Move($stage,$file,$true)
            } finally { if (Test-Path $stage) { Remove-Item -LiteralPath $stage } }
        }
    } finally { $zip.Dispose() }
}
foreach ($relative in $resources) {
    $file = Join-Path $dest $relative
    if (!(Test-Path $file) -or ($files.ContainsKey($relative) -and (Get-FileHash $file).Hash -ne $files[$relative])) {
        throw "Missing or incompatible dependency: $relative. Use -Assets <HamType ZIP>."
    }
}
