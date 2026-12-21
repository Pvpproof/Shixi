# Dot-sourced by build.ps1. All network access is confined to the build,
# not installation or first run. Cache only artifacts with pinned SHA-256.
$voiceVersion = '1.12.39'
$module = 'org.k2fsa.sherpa.onnx'
$nupkg = "$module.$voiceVersion.nupkg"
$managed = Get-ShixiArtifact $nupkg '0E7F1470B9262CD1981F3F34486C512E4FC8D92DF21C80DCA22AE88CFF09E60A' @(
    "https://api.nuget.org/v3-flatcontainer/$module/$voiceVersion/$nupkg",
    "https://repo.huaweicloud.com/artifactory/api/nuget/v3/nuget-remote/$module/$voiceVersion/$nupkg"
) -TimeoutSec 20
$zip = [IO.Compression.ZipFile]::OpenRead($managed)
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('lib/net45/sherpa-onnx.dll'),(Join-Path $payload 'sherpa-onnx.dll'),$true)
} finally { $zip.Dispose() }
$release = "sherpa-onnx-v$voiceVersion-win-x64-shared-MT-Release-no-tts-lib"
$archive = Get-ShixiArtifact "sherpa-$voiceVersion-no-tts.tar.bz2" '50ACA0C9A534EBABEDFEEF3696BB92673AB099D90FC772948127A247ADAFE3F8' @(
    "https://github.com/k2-fsa/sherpa-onnx/releases/download/v$voiceVersion/$release.tar.bz2"
)
# On Windows Server 2022 the inbox tar can hang in its external bzip2 helper.
# Use the hosted runner's Python standard library there. Local builds still
# use Windows tar with relative paths and do not require Python.
function Expand-ShixiVoiceRuntime {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.WorkingDirectory = (Get-Location).Path
    $archiveName = [IO.Path]::GetFileName($archive)
    if ($env:GITHUB_ACTIONS -eq 'true') {
        $start.FileName = (Get-Command python.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
        $start.Arguments = '-I -S -B tools/unpack_voice.py ".deps/{0}" "{1}"' -f $archiveName, $release
    } else {
        $start.FileName = Join-Path ([Environment]::SystemDirectory) 'tar.exe'
        $start.Arguments = '-xf ".deps/{0}" -C build/app --strip-components 2 "{1}/lib/sherpa-onnx-c-api.dll" "{1}/lib/onnxruntime.dll"' -f $archiveName, $release
    }
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $watch = [Diagnostics.Stopwatch]::StartNew()
    Write-Host "[deps] Extracting voice runtime using $($start.FileName) (limit 45 s)"
    $extract = [Diagnostics.Process]::Start($start)
    try {
        $extract.StandardInput.Close()
        if (-not $extract.WaitForExit(45000)) {
            $extract.Kill()
            throw 'Voice runtime extraction timed out after 45 s.'
        }
        if ($extract.ExitCode -ne 0) { throw "Voice runtime extraction failed (exit $($extract.ExitCode))." }
    } finally { $extract.Dispose() }
    Write-Host "[deps] Voice runtime extracted ($($watch.Elapsed.TotalSeconds.ToString('F1')) s)"
}
Expand-ShixiVoiceRuntime
if ((Get-FileHash -LiteralPath "$payload\sherpa-onnx-c-api.dll").Hash -ne '02121CE74A994F188E839BDD67110A9EABC33BC26B2E03195499CF99FA4A50E4' -or
    (Get-FileHash -LiteralPath "$payload\onnxruntime.dll").Hash -ne '756C938B0F2D14C45C7AD469C6429041D7E905EE6C6AD6049AA67CE937567E97') {
    throw 'Unexpected voice runtime checksum.'
}
Write-Host '[deps] Verified both voice runtime DLLs'
$revision = 'b9be81f36bb3121ec28fa09ed64da61bf6fb7ea5'
$model = 'pengzhendong/offline-paraformer-zh'
$mirror = 'https://huggingface.co/csukuangfj/sherpa-onnx-paraformer-zh-2024-03-09/resolve/906992d326ebf0c5171cde675aa0902be9e5bc6c'
$hashes = @{
    'model.int8.onnx' = '90BC03034AE1BEF9575F8CC798CD1519C8BE8AA9E8B458A033E32017FF4D584C'
    'tokens.txt' = '6C0E3B35CECE259829E6CB5B8D90D13DB88F61EA3A2953D11898E4B2BFD7A2E2'
}
$null = New-Item -ItemType Directory -Path '.deps\voice' -Force
foreach ($name in @('tokens.txt','model.int8.onnx')) {
    $seconds = if ($name -eq 'tokens.txt') { 20 } else { 210 }
    # Both revisions contain the identical model and vocabulary. Prefer the nearer host on Actions.
    $sources = @("https://modelscope.cn/models/$model/resolve/$revision/$name", "$mirror/$name")
    if ($env:GITHUB_ACTIONS -eq 'true') { [array]::Reverse($sources) }
    $path = Get-ShixiArtifact "voice\$name" $hashes[$name] $sources -TimeoutSec $seconds
    $target = Join-Path $payload $name
    if (-not (Test-Path -LiteralPath $target) -or (Get-FileHash -LiteralPath $target).Hash -ne $hashes[$name]) {
        Copy-Item -LiteralPath $path -Destination $target -Force
    }
}
Invoke-ShixiCompiler /target:exe /out:build\app\Shixi.Speech.exe /r:build\app\sherpa-onnx.dll build\Version.g.cs tools\SpeechWorker.cs tools\VoicePacket.cs
$voiceFiles = @('Shixi.Speech.exe','sherpa-onnx.dll','sherpa-onnx-c-api.dll','onnxruntime.dll','model.int8.onnx','tokens.txt')
