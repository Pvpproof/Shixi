# Dot-sourced by build.ps1. All network access is confined to the build,
# not installation or first run. Cache only artifacts with pinned SHA-256.
function Get-ShixiArtifact([string]$Name, [string]$Digest, [string[]]$Sources) {
    $path = Join-Path (Resolve-Path -LiteralPath '.deps').Path $Name
    if (-not (Test-Path -LiteralPath $path)) {
        $part = $path + '.part'
        $ProgressPreference = 'SilentlyContinue'
        foreach ($source in $Sources) {
            try {
                Invoke-WebRequest -Uri $source -UseBasicParsing -OutFile $part -TimeoutSec 420
                if ((Get-FileHash -LiteralPath $part -Algorithm SHA256).Hash -ne $Digest) {
                    throw "Checksum mismatch: $Name"
                }
                Move-Item -LiteralPath $part -Destination $path
                break
            } catch {
                if ($source -eq $Sources[-1]) { throw }
                Write-Warning "Could not obtain $Name. Trying the next pinned source."
            }
        }
    }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Digest) {
        throw "Unexpected $Name checksum"
    }
    return $path
}
$voiceVersion = '1.12.39'
$module = 'org.k2fsa.sherpa.onnx'
$nupkg = "$module.$voiceVersion.nupkg"
$managed = Get-ShixiArtifact $nupkg '0E7F1470B9262CD1981F3F34486C512E4FC8D92DF21C80DCA22AE88CFF09E60A' @(
    "https://api.nuget.org/v3-flatcontainer/$module/$voiceVersion/$nupkg",
    "https://repo.huaweicloud.com/artifactory/api/nuget/v3/nuget-remote/$module/$voiceVersion/$nupkg"
)
$zip = [IO.Compression.ZipFile]::OpenRead($managed)
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('lib/net45/sherpa-onnx.dll'),(Join-Path $payload 'sherpa-onnx.dll'),$true)
} finally { $zip.Dispose() }
$release = "sherpa-onnx-v$voiceVersion-win-x64-shared-MT-Release-no-tts-lib"
$archive = Get-ShixiArtifact "sherpa-$voiceVersion-no-tts.tar.bz2" '50ACA0C9A534EBABEDFEEF3696BB92673AB099D90FC772948127A247ADAFE3F8' @(
    "https://github.com/k2-fsa/sherpa-onnx/releases/download/v$voiceVersion/$release.tar.bz2"
)
& tar.exe -xjf $archive -C $payload --strip-components 2 "$release/lib/sherpa-onnx-c-api.dll" "$release/lib/onnxruntime.dll"
if ($LASTEXITCODE -ne 0) { throw 'Voice runtime extraction failed.' }
if ((Get-FileHash -LiteralPath "$payload\sherpa-onnx-c-api.dll").Hash -ne '02121CE74A994F188E839BDD67110A9EABC33BC26B2E03195499CF99FA4A50E4' -or
    (Get-FileHash -LiteralPath "$payload\onnxruntime.dll").Hash -ne '756C938B0F2D14C45C7AD469C6429041D7E905EE6C6AD6049AA67CE937567E97') {
    throw 'Unexpected voice runtime checksum.'
}
$revision = 'b9be81f36bb3121ec28fa09ed64da61bf6fb7ea5'
$rootUri = 'https://modelscope.cn/models/pengzhendong/offline-paraformer-zh/resolve'
$hashes = @{
    'model.int8.onnx' = '90BC03034AE1BEF9575F8CC798CD1519C8BE8AA9E8B458A033E32017FF4D584C'
    'tokens.txt' = '6C0E3B35CECE259829E6CB5B8D90D13DB88F61EA3A2953D11898E4B2BFD7A2E2'
}
$null = New-Item -ItemType Directory -Path '.deps\voice' -Force
foreach ($name in $hashes.Keys) {
    $path = Get-ShixiArtifact "voice\$name" $hashes[$name] @("$rootUri/$revision/$name","$rootUri/master/$name")
    $target = Join-Path $payload $name
    if (-not (Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target).Hash -ne $hashes[$name]) {
        Copy-Item -LiteralPath $path -Destination $target -Force
    }
}
Invoke-ShixiCompiler /target:exe /out:build\app\Shixi.Speech.exe /r:build\app\sherpa-onnx.dll build\Version.g.cs tools\SpeechWorker.cs
$voiceFiles = @('Shixi.Speech.exe','sherpa-onnx.dll','sherpa-onnx-c-api.dll','onnxruntime.dll','model.int8.onnx','tokens.txt')
