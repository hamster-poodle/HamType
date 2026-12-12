param([string]$KoeType = "$PSScriptRoot\..\KoeType\app")
$ErrorActionPreference = 'Stop'
$dest = "$PSScriptRoot\deps"
$files = @{
    'Spelling.dll' = '313C767ED85DC6F936D23871B90C5E29CDD59A6A35F287B04B949CE536272202'
    'models\mmbert.onnx' = '4B1A314180B1077DE39B0823B5557A1EA0F284C8EAA5D762D53036ADE17F08FE'
    'models\mmbert.bpe' = '5D1C4CD3E6AF9E25397C394DB2D8349F7BD80FD3BC0B5D76FACA1F375F7B0D99'
}
foreach ($relative in $files.Keys) {
    $file = Join-Path $dest $relative
    $source = if (Test-Path $file) { $file } else { Join-Path $KoeType $relative }
    if (!(Test-Path $source) -or (Get-FileHash $source).Hash -ne $files[$relative]) {
        throw "Missing or incompatible dependency: $relative. Use -KoeType <extracted HamType preview folder>."
    }
}
foreach ($relative in (@($files.Keys) + @('licenses\mmBERT-MIT.txt','licenses\onnxruntime-LICENSE',
    'licenses\onnxruntime-ThirdPartyNotices.txt','licenses\netcore-LICENSE.txt',
    'licenses\netcore-THIRD-PARTY-NOTICES.txt','licenses\windowsdesktop-LICENSE.txt'))) {
    $file = Join-Path $dest $relative
    if (Test-Path $file) { continue }
    New-Item -Type Directory (Split-Path $file) -Force | Out-Null
    $source = (Resolve-Path (Join-Path $KoeType $relative)).Path
    if ([IO.Path]::GetPathRoot($source) -eq [IO.Path]::GetPathRoot($file)) {
        New-Item -ItemType HardLink -Path $file -Target $source | Out-Null
    } else {
        Copy-Item $source $file
    }
}
