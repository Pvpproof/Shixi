# Dot-sourced after building the complete offline release. The compact setup is
# optional. Its signed EXE carries only the components not present in the index.
function New-ShixiIncremental {
    $base = $RepairBaseUrl
    $publishable = -not [string]::IsNullOrWhiteSpace($base)
    if (-not $publishable) {
        if (-not $Test) { return }
        $base = 'https://updates.example.org/shixi/'
    }
    $address = $null
    if ($base.Length -gt 512 -or $base -notmatch '\Ahttps://[A-Za-z0-9.-]+(?::[0-9]{1,5})?(?:/[A-Za-z0-9._~/-]*)?\z' -or
        $base -match '/\.{1,2}(?:/|\z)' -or -not [Uri]::TryCreate($base.TrimEnd('/')+'/',[UriKind]::Absolute,[ref]$address) -or
        $address.HostNameType -ne [UriHostNameType]::Dns -or $address.IsLoopback -or $address.Port -lt 1 -or
        $address.Host.IndexOf('.') -le 0 -or $address.Host.EndsWith('.') -or $address.Host -match '\.(local|localhost|internal|lan|home)$') {
        throw 'RepairBaseUrl must be a public HTTPS directory without credentials or parameters.'
    }
    $index = Get-Content -LiteralPath 'tools\repair-index.json' -Encoding UTF8 -Raw | ConvertFrom-Json
    if ($index.version -notmatch '\A\d+\.\d+\.\d+\z' -or ([version]$index.version -ge [version]$version) -or
        $index.size -lt 1 -or $index.size -gt 256MB -or $index.sha256 -cnotmatch '\A[a-f0-9]{64}\z') {
        if (-not $publishable -and $index.version -eq $version) {
            Write-Host '[build] This version is itself the full repair source.'
            return
        }
        throw 'Invalid or non-previous repair index. Update the index from an authenticated full installer.'
    }

    $allowed = @('model.int8.onnx','tokens.txt','VoiceNotices.txt','sherpa-onnx.dll','sherpa-onnx-c-api.dll',
                 'onnxruntime.dll','Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll','WebView2Loader.dll','LICENSE.txt')
    $present = @{}
    $reused = @()
    $end = 0L
    foreach ($block in $index.files | Sort-Object offset) {
        $fileName = $block.name
        if ($allowed -cnotcontains $fileName -or $present.ContainsKey($fileName) -or
            $block.offset -lt $end -or $block.compressed -le 0 -or $block.offset -gt $index.size-$block.compressed -or
            $block.size -le 0 -or $block.size -gt 256MB -or $block.sha256 -cnotmatch '\A[a-f0-9]{64}\z' -or
            $block.packedSha256 -cnotmatch '\A[a-f0-9]{64}\z') { throw 'Invalid repair component metadata.' }
        $end = $block.offset+$block.compressed
        $present[$fileName]=$true
        if ($wanted -cnotcontains $fileName) { continue }
        $target = Join-Path $payload $fileName
        if ((Get-Item -LiteralPath $target).Length -eq $block.size -and (Get-FileHash -LiteralPath $target).Hash -eq $block.sha256) {
            $reused += $block
        }
    }
    if (-not $reused.Count -or $reused.name -cnotcontains 'model.int8.onnx') {
        if ($publishable) { throw 'The model changed. Publish the full installer and generate a new repair index.' }
        Write-Warning 'Model differs from the repair source. Only a full update can be produced.'
        return
    }
    $included = @($wanted | Where-Object { $reused.name -cnotcontains $_ })
    $meta = [ordered]@{baseUrl=$address.AbsoluteUri;version=$index.version;size=$index.size;sha256=$index.sha256;files=$reused}
    $encoded = $meta | ConvertTo-Json -Compress -Depth 5
    [IO.File]::WriteAllText((Join-Path (Get-Location).Path 'build\reuse.json'),$encoded,[Text.UTF8Encoding]::new($false))

    $small = Join-Path (Get-Location).Path 'build\incremental.zip'
    $archive = [IO.Compression.ZipFile]::Open($small+'.new',[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach($name in $included) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $payload $name),$name)
        }
    } finally { $archive.Dispose() }
    Move-Item -LiteralPath ($small+'.new') -Destination $small -Force
    $common = $shared + $launchers + @('/r:System.IO.Compression.dll',"/resource:$small,package.zip",
        '/resource:build\reuse.json,reuse.json','native\DataLocation.cs','native\WindowChrome.cs','native\Updates.cs','installer\Setup.cs',
        'installer\ComponentPlan.cs','installer\RepairSource.cs')
    $mini = if ($publishable) { "dist\ShixiUpdate-$version.exe" } else { 'build\IncrementalPreview.exe' }
    $define = if ($publishable) { '/define:INCREMENTAL' } else { '/define:INCREMENTAL;PREVIEW' }
    Invoke-ShixiCompiler /target:winexe $define /out:build\ManagedSetup.exe @common
    . .\tools\Bootstrap.ps1
    $total = ($reused | Measure-Object -Property compressed -Sum).Sum
    New-ShixiBootstrap -Destination $mini -Site $address.Authority -DownloadBytes $total -ForRelease $publishable
    $bytes=(Get-Item -LiteralPath $mini).Length
    if ($bytes -ge (Get-Item -LiteralPath $appZip).Length) { throw 'Incremental package is unexpectedly large.' }
    Write-Host "[build] Compact setup $mini ($bytes bytes), $($reused.Count) components reused from $($index.version)"
    Write-Host "[build] Bundled files: $($included -join ', ')"
    if ($Test) {
        Invoke-ShixiCompiler /target:exe '/define:INCREMENTAL;INSTALL_TEST' /out:build\IncrementalTests.exe @common tests\IncrementalSetupTests.cs
        & .\build\IncrementalTests.exe $appZip
        if ($LASTEXITCODE -ne 0) { throw 'Incremental setup tests failed' }
    }
}
New-ShixiIncremental
