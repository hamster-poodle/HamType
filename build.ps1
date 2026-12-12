#requires -Version 7.0
param(
    [string]$Assets,
    [string]$Output = 'app',
    [switch]$Test,
    [switch]$Zip
)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    & ./prepare.ps1 -Assets $Assets
    $base = [IO.Path]::GetFullPath($Output, $PSScriptRoot)
    if (Get-Process -Name HamType -ErrorAction SilentlyContinue | Where-Object Path -EQ "$base\HamType.exe") {
        throw 'The build folder is in use by HamType.'
    }
    dotnet publish src/Windows/HamType.csproj -c Release -r win-x64 --self-contained true -o $base
    if ($LASTEXITCODE) { throw 'Publish failed' }
    $env:HAMTYPE_APP = $base
    if ($Test) { & ./native/build.cmd test } else { & ./native/build.cmd }
    if ($LASTEXITCODE) { throw 'Native build failed' }

    # Use the actual publish list, not the contents of the user's working directory.
    $records = Get-ChildItem 'src\Windows\obj\Release\net10.0-windows\win-x64\PublishOutputs.*.txt'
    $outputs = @($records | Get-Content | Where-Object {
        $_.StartsWith("$base\", [StringComparison]::OrdinalIgnoreCase) -and $_ -notlike '*.lib'
    } | Sort-Object -Unique)
    if ($outputs -notcontains "$base\HamType.exe") { throw 'No matching publish manifest.' }
    $outputs += "$base\HamTypeTip.dll"
    foreach ($group in 'models','licenses') {
        New-Item -ItemType Directory -Path "$base\$group" -Force | Out-Null
        foreach ($file in Get-ChildItem "deps\$group" -File) {
            $to = "$base\$group\$($file.Name)"
            if (!(Test-Path $to)) {
                New-Item -ItemType HardLink -Path $to -Target $file.FullName | Out-Null
            } elseif ((Get-FileHash $to).Hash -ne (Get-FileHash $file.FullName).Hash) {
                throw "Different dependency already exists: $to"
            }
            $outputs += $to
        }
    }
    foreach ($file in 'README.md','THIRD_PARTY.md','install\Install.cmd','install\Uninstall.cmd') {
        Copy-Item $file $base -Force
        $outputs += Join-Path $base (Split-Path -Leaf $file)
    }
    $manifest = foreach ($file in $outputs) {
        $hash = (Get-FileHash -LiteralPath $file).Hash
        "$hash  $([IO.Path]::GetRelativePath($base,$file))"
    }
    $manifest | Set-Content "$base\HamType.files" -Encoding utf8NoBOM

    if ($Test) {
        dotnet run --project tests/Check.csproj -c Release -- "$base\models"
        if ($LASTEXITCODE) { throw 'Engine test failed' }
        dotnet run --project tests/Window/Window.csproj -c Release -- "$base\models"
        if ($LASTEXITCODE) { throw 'WPF test failed' }
        & ./out/tsf.exe "$base\HamTypeTip.dll"
        if ($LASTEXITCODE) { throw 'TSF test failed' }
    }
    if ($Zip) {
        $name = 'HamType-0.1.0-preview.3-Windows-x64.zip'
        $archive = Join-Path $PSScriptRoot $name
        $tmp = "$PSScriptRoot\out\$([guid]::NewGuid()).zip"
        $writer = [IO.Compression.ZipFile]::Open($tmp, 'Create')
        try {
            foreach ($file in ($outputs + "$base\HamType.files")) {
                $entry = [IO.Path]::GetRelativePath($base, $file).Replace('\','/')
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($writer,$file,$entry,'Optimal') | Out-Null
            }
        } finally { $writer.Dispose() }
        $reader = [IO.Compression.ZipFile]::OpenRead($tmp)
        try {
            foreach ($line in $manifest) {
                $entry = $reader.GetEntry($line.Substring(66).Replace('\','/'))
                $stream = $entry.Open()
                try {
                    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) -ne $line.Substring(0,64)) {
                        throw "Archive mismatch: $entry"
                    }
                } finally { $stream.Dispose() }
            }
            Write-Host "Verified $($reader.Entries.Count) ZIP entries"
        } finally { $reader.Dispose() }
        [IO.File]::Move($tmp, $archive, $true)
        "$((Get-FileHash $archive).Hash)  $name" | Set-Content "$archive.sha256" -Encoding ascii
    }
} finally {
    Remove-Item Env:HAMTYPE_APP -ErrorAction SilentlyContinue
    Pop-Location
}
