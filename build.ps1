#requires -Version 7.0
param(
    [string]$Assets,
    [string]$Output = 'app',
    [switch]$Test,
    [switch]$Zip,
    [switch]$Bundle
)
$ErrorActionPreference = 'Stop'
$bundleStage = $null
Push-Location $PSScriptRoot
try {
    $modelFiles = & ./prepare.ps1 -Assets $Assets
    $base = [IO.Path]::GetFullPath($Output, $PSScriptRoot)
    if (Get-Process -Name HamType -ErrorAction SilentlyContinue | Where-Object Path -EQ "$base\HamType.exe") {
        throw 'The build folder is in use by HamType.'
    }
    $launcher = "$PSScriptRoot\out\package\HamType.exe"
    $publishArgs = @()
    if ($Zip -or $Bundle) {
        New-Item -Type Directory -Path (Split-Path $launcher) -Force | Out-Null
        $publishArgs += "-p:PortableLauncherPath=$launcher"
    }
    dotnet publish src/Windows/HamType.csproj -c Release -r win-x64 --self-contained true -o $base @publishArgs
    if ($LASTEXITCODE) { throw 'Publish failed' }
    $env:HAMTYPE_APP = $base
    if ($Test) { & ./native/build.cmd test } else { & ./native/build.cmd }
    if ($LASTEXITCODE) { throw 'Native build failed' }

    # Use the actual publish list, not the contents of the user's working directory.
    $framework = ([xml](Get-Content 'Directory.Build.props' -Raw)).Project.PropertyGroup.TargetFramework
    $records = Get-ChildItem "src\Windows\obj\Release\$framework\win-x64\PublishOutputs.*.txt"
    $outputs = @($records | Get-Content | Where-Object {
        $_.StartsWith("$base\", [StringComparison]::OrdinalIgnoreCase) -and $_ -notlike '*.lib'
    } | Sort-Object -Unique)
    if ($outputs -notcontains "$base\HamType.exe") { throw 'No matching publish manifest.' }
    $outputs += "$base\HamTypeHost.dll"
    foreach ($relative in $modelFiles) {
        $from = "$PSScriptRoot\deps\$relative"
        $to = Join-Path $base $relative
        New-Item -ItemType Directory -Path (Split-Path $to) -Force | Out-Null
        if (!(Test-Path -LiteralPath $to)) {
            if ([IO.Path]::GetPathRoot($to) -eq [IO.Path]::GetPathRoot($from)) {
                New-Item -ItemType HardLink -Path $to -Target $from | Out-Null
            } else { Copy-Item -LiteralPath $from -Destination $to }
        } elseif ((Get-FileHash -LiteralPath $to).Hash -ne (Get-FileHash -LiteralPath $from).Hash) {
            throw "Different dependency already exists: $to"
        }
        $outputs += $to
    }

    # Use the notices from the exact packages that supplied the published binaries.
    $libraries = (Get-Content -LiteralPath "$base\HamType.deps.json" -Raw | ConvertFrom-Json -AsHashtable).libraries.Keys
    $roots = (Get-Content 'src\Windows\obj\project.assets.json' -Raw | ConvertFrom-Json -AsHashtable).packageFolders.Keys
    function Package([string]$id) {
        $key = @($libraries -like "$id/*")
        if ($key.Count -ne 1) { throw "Expected one published $id package" }
        $relative = ($key[0] -replace '^runtimepack\.','').ToLowerInvariant()
        foreach ($root in $roots) {
            $path = Join-Path $root $relative
            if (Test-Path -LiteralPath $path) { return $path }
        }
        throw "Missing restored package: $relative"
    }
    $net = Package 'runtimepack.Microsoft.NETCore.App.Runtime.win-x64'
    $desktop = Package 'runtimepack.Microsoft.WindowsDesktop.App.Runtime.win-x64'
    $ort = Package 'Microsoft.ML.OnnxRuntime'
    $tensors = Package 'System.Numerics.Tensors'
    $notices = [ordered]@{
        'netcore-LICENSE.txt' = "$net\LICENSE.TXT"
        'netcore-THIRD-PARTY-NOTICES.txt' = "$net\THIRD-PARTY-NOTICES.TXT"
        'windowsdesktop-LICENSE.txt' = "$desktop\LICENSE"
        'onnxruntime-LICENSE' = "$ort\LICENSE"
        'onnxruntime-ThirdPartyNotices.txt' = "$ort\ThirdPartyNotices.txt"
        'tensors-LICENSE.txt' = "$tensors\LICENSE.TXT"
        'tensors-THIRD-PARTY-NOTICES.txt' = "$tensors\THIRD-PARTY-NOTICES.TXT"
    }
    foreach ($notice in $notices.Keys) {
        $to = "$base\licenses\$notice"
        # Replace the directory entry, never write through a hard link from a previous build.
        Copy-Item -LiteralPath $notices[$notice] -Destination "$to.tmp" -Force
        [IO.File]::Move("$to.tmp", $to, $true)
        $outputs += $to
    }
    New-Item -ItemType Directory -Path "$base\docs\readme" -Force | Out-Null
    foreach ($file in 'README.md','GUIDE.md','LICENSE','THIRD_PARTY.md',
            'docs\readme\hamtype.svg','docs\readme\windows.svg','docs\readme\conversion.svg') {
        $to = Join-Path $base $file
        Copy-Item -LiteralPath $file -Destination $to -Force
        $outputs += $to
    }
    if ($Zip -or $Bundle) {
        $updatesPath = "$PSScriptRoot\..\KoeType\windows-updates.json"
        if ($Bundle) {
            $bundleStage = "$PSScriptRoot\out\KoeType-$([guid]::NewGuid())"
            & "$PSScriptRoot\..\KoeType\build.ps1" -BundleDirectory $bundleStage
            $updatesPath = "$bundleStage\app\windows-updates.json"
        }
        $updates = Get-Content -LiteralPath $updatesPath -Raw | ConvertFrom-Json -AsHashtable -NoEnumerate
        if ($updates['Bundle'] -isnot [string] -or $updates['Bundle'] -cnotin 'KoeType','HamType') {
            throw 'Invalid Bundle in windows-updates.json: expected KoeType or HamType.'
        }
        $version = [Diagnostics.FileVersionInfo]::GetVersionInfo("$base\HamType.dll").ProductVersion.Split('+')[0]
        if (!$version -or ![object]::Equals($version, $updates['HamType'])) {
            throw "HamType.dll ($version) does not match windows-updates.json ($($updates['HamType']))."
        }
    }

    $previous = @(if (Test-Path -LiteralPath "$base\HamType.files") { Get-Content -LiteralPath "$base\HamType.files" })
    $marker = "$base\windows-updates.json"
    if (Test-Path -LiteralPath $marker -PathType Leaf) {
        $hash = (Get-FileHash -LiteralPath $marker).Hash
        if ($previous -ccontains "$hash  windows-updates.json") { Remove-Item -LiteralPath $marker }
        elseif ($Bundle) { throw "Refusing to overwrite an untracked or modified file: $marker" }
    }
    if ($Bundle) {
        [IO.File]::Move($updatesPath, $marker)
        $outputs += $marker
    }
    $manifest = foreach ($file in $outputs) {
        $hash = (Get-FileHash -LiteralPath $file).Hash
        "$hash  $([IO.Path]::GetRelativePath($base,$file))"
    }
    # The host reads the first record. Portable builds identify the entire
    # payload; Setup gives each installed copy its own generation.
    $inputHash = (Get-FileHash 'out\HamTypeInput.dll').Hash
    $identity = [Text.Encoding]::UTF8.GetBytes($inputHash + ($manifest -join "`n"))
    $generation = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($identity)).Substring(0,32)
    $inputName = "HamTypeInput.$generation.dll"
    [IO.File]::Move("$PSScriptRoot\out\HamTypeInput.dll", "$base\$inputName", $true)
    $manifest = @("$inputHash  $inputName") + $manifest
    $manifest | Set-Content "$base\HamType.files" -Encoding utf8NoBOM
    if ($previous[0] -cmatch '^([A-F0-9]{64})  (HamTypeInput\.[A-F0-9]{32}\.dll)$' -and $Matches[2] -ne $inputName) {
        $old = "$base\$($Matches[2])"
        if ((Test-Path -LiteralPath $old) -and (Get-FileHash -LiteralPath $old).Hash -eq $Matches[1]) {
            Remove-Item -LiteralPath $old
        }
    }

    if ($Test) {
        dotnet run --project tests/Check.csproj -c Release -- "$base\models"
        if ($LASTEXITCODE) { throw 'Engine test failed' }
        dotnet run --project tests/Window/Window.csproj -c Release -- "$base\models" "$PSScriptRoot\out\tsf.exe"
        if ($LASTEXITCODE) { throw 'WPF or isolated TSF test failed' }
    }
    if ($Zip -or $Bundle) {
        if ($Bundle) {
            $root = 'HamType-KoeType'
            $name = "$root-Windows-x64.zip"
        } else {
            $root = 'HamType'
            $name = "HamType-$version-Windows-x64.zip"
            $url = "https://github.com/hamster-poodle/HamType/releases/download/v$version/$name"
            foreach ($doc in 'README.md','RELEASE.md') {
                if (!(Get-Content -LiteralPath $doc -Raw).Contains($url)) { throw "Update download link in $doc to $url" }
            }
        }
        $entries = [ordered]@{
            "$root/HamType.exe" = $launcher
            "$root/Install.cmd" = "$PSScriptRoot\install\Install.cmd"
            "$root/Uninstall.cmd" = "$PSScriptRoot\install\Uninstall.cmd"
            "$root/はじめに.txt" = "$PSScriptRoot\install\はじめに.txt"
            "$root/app/HamType.files" = "$base\HamType.files"
        }
        $hashes = @{}
        foreach ($entry in $entries.Keys) { $hashes[$entry] = (Get-FileHash -LiteralPath $entries[$entry]).Hash }
        foreach ($line in $manifest) {
            $entry = "$root/app/" + $line.Substring(66).Replace('\','/')
            $entries.Add($entry, (Join-Path $base $line.Substring(66)))
            $hashes[$entry] = $line.Substring(0,64)
        }
        if ($Bundle) {
            # Only files from the HamType manifest are installed with the IME.
            # The two portable apps share identical DLLs and a single mmBERT.
            foreach ($file in Get-ChildItem -LiteralPath $bundleStage -Recurse -File) {
                $path = [IO.Path]::GetRelativePath($bundleStage, $file.FullName).Replace('\','/')
                if ($path -eq 'app/KoeType.exe') { continue }
                if ($path -match '^app/(README\.md|GUIDE\.md|THIRD_PARTY\.md|LICENSE|docs/)') {
                    $path = 'KoeType/' + $path.Substring(4)
                }
                $entry = "$root/$path"
                $hash = (Get-FileHash -LiteralPath $file.FullName).Hash
                if ($entries.Contains($entry)) {
                    if ($hashes[$entry] -ne $hash) { throw "Incompatible bundle file: $entry" }
                    continue
                }
                $entries.Add($entry, $file.FullName)
                $hashes[$entry] = $hash
            }
            foreach ($required in 'KoeType.exe','app/KoeType.dll','app/Hamster.Spelling.dll','app/models/kana.bin',
                    'app/models/mmbert.onnx','app/models/mmbert.bpe','app/licenses/mmBERT-MIT.txt','app/native/transcribe.dll') {
                if (!$entries.Contains("$root/$required")) { throw "Missing bundle file: $required" }
            }
        }
        $archive = Join-Path $PSScriptRoot $name
        $tmp = "$PSScriptRoot\out\$([guid]::NewGuid()).zip"
        $writer = [IO.Compression.ZipFile]::Open($tmp, 'Create')
        try {
            foreach ($entry in $entries.Keys) {
                [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($writer,$entries[$entry],$entry,'Optimal') | Out-Null
            }
        } finally { $writer.Dispose() }
        $reader = [IO.Compression.ZipFile]::OpenRead($tmp)
        try {
            if ($reader.Entries.Count -ne $entries.Count) { throw 'Unexpected ZIP contents' }
            foreach ($entry in $entries.Keys) {
                $stream = $reader.GetEntry($entry).Open()
                try {
                    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) -ne $hashes[$entry]) {
                        throw "Archive mismatch: $entry"
                    }
                } finally { $stream.Dispose() }
            }
            Write-Host "Verified $($reader.Entries.Count) ZIP entries"
        } finally { $reader.Dispose() }
        [IO.File]::Move($tmp, $archive, $true)
        "$((Get-FileHash $archive).Hash)  $name" | Set-Content "$archive.sha256" -Encoding ascii
        Write-Host $archive
    }
} finally {
    if ($bundleStage -and (Test-Path -LiteralPath $bundleStage)) { Remove-Item -LiteralPath $bundleStage -Recurse -Force }
    Remove-Item Env:HAMTYPE_APP -ErrorAction SilentlyContinue
    Pop-Location
}
