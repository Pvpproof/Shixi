#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Test, [switch]$Smoke, [switch]$AppOnly, [string]$RepairBaseUrl = '', [switch]$WithSystemSpeech, [switch]$Preview)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($WithSystemSpeech -and -not $Smoke) { throw 'WithSystemSpeech requires -Smoke on a desktop with a working Windows speech synthesizer.' }
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {throw 'The Windows .NET Framework 4.8 compiler is required.'}
function Invoke-ShixiCompiler {
    & $compiler '/nologo' '/codepage:65001' '/platform:x64' '/optimize+' '/warn:4' @args
    if ($LASTEXITCODE -ne 0) {throw "Build failed ($LASTEXITCODE)."}
}
function Invoke-ShixiTest ([string]$target) {
    Write-Host "[test] $target"
    & $target
    if ($LASTEXITCODE -ne 0) {throw "Test failed: $target"}
}
# Time limits include redirects and the response body. Keep diagnostics off the success stream:
# callers use the return value as a single path in both Windows PowerShell 5.1 and PowerShell 7.
function Get-ShixiArtifact([string]$Name, [string]$Digest, [string[]]$Sources, [int]$TimeoutSec = 60) {
    $path = Join-Path (Resolve-Path -LiteralPath '.deps').Path $Name
    if (Test-Path -LiteralPath $path) {
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Digest) {
            throw "Unexpected cached $Name checksum"
        }
        Write-Host "[deps] $Name verified in cache"
        return $path
    }
    $part = $path + '.part'
    $curl = Join-Path $env:WINDIR 'System32\curl.exe'
    for ($i = 0; $i -lt $Sources.Count; $i++) {
        $source = $Sources[$i]
        $origin = ([uri]$source).Host
        $clock = [Diagnostics.Stopwatch]::StartNew()
        Write-Host "[deps] $Name from $origin ($($i+1)/$($Sources.Count), limit $TimeoutSec s)"
        try {
            $stats = & $curl --disable --silent --show-error --fail --location --proto '=https' --proto-redir '=https' `
                --connect-timeout 12 --max-time $TimeoutSec --speed-time 25 --speed-limit 8192 `
                --output $part --write-out 'HTTP %{http_code}, %{size_download} bytes' $source
            if ($LASTEXITCODE -ne 0) { throw "curl exit $LASTEXITCODE ($stats)" }
            if ((Get-FileHash -LiteralPath $part -Algorithm SHA256).Hash -ne $Digest) {
                throw "SHA-256 mismatch ($stats)"
            }
            Move-Item -LiteralPath $part -Destination $path
            Write-Host "[deps] $Name verified ($stats, $($clock.Elapsed.TotalSeconds.ToString('F1')) s)"
            return $path
        } catch {
            $reason = "[deps] $Name from $origin failed after $($clock.Elapsed.TotalSeconds.ToString('F1')) s: $($_.Exception.Message)"
            if ($i -eq $Sources.Count - 1) { throw $reason }
            Write-Warning $reason
        }
    }
    throw "No download source for $Name"
}
foreach ($dir in @('.deps','build','dist','build/app')) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
}
$version = (Get-Content -LiteralPath 'version.txt' -Raw).Trim()
if ($version -notmatch '\A\d{1,5}\.\d{1,5}\.\d{1,5}\z') { throw 'Invalid version' }
$webview = '1.0.4402.50'
$expected = 'CE932A5FC2E49A050839434EEC3D31F8FF0B7CB8E2FFCC79CB541B256F4B1F2B'
$uri = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$webview/microsoft.web.webview2.$webview.nupkg"
$file = Get-ShixiArtifact 'webview2.nupkg' $expected @($uri)
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($file)
$payload = Join-Path $PSScriptRoot 'build\app'
$dlls = @('Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.WinForms.dll')
try {
    foreach ($name in @('runtimes/win-x64/native/WebView2Loader.dll','LICENSE.txt') + @($dlls | ForEach-Object {'lib/net462/'+$_})) {
        $to = Join-Path $payload ([IO.Path]::GetFileName($name))
        [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($name),$to,$true)
    }
} finally { $zip.Dispose() }
Copy-Item -LiteralPath 'native\Shixi.exe.config' -Destination $payload -Force
$meta = @"
using System.Reflection;
[assembly: AssemblyTitle("Shixi")]
[assembly: AssemblyProduct("Shixi")]
[assembly: AssemblyVersion("$version.0")]
[assembly: AssemblyFileVersion("$version.0")]
[assembly: AssemblyInformationalVersion("$version")]
"@
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'build\Version.g.cs'),$meta)
Write-Host "[build] Generating icon and compiling Shixi $version ($($PSVersionTable.PSVersion))"
Invoke-ShixiCompiler /target:exe /out:build\Icon.exe /reference:System.Drawing.dll tools\Icon.cs
& .\build\Icon.exe 'tools\Shixi.png' 'build\Shixi.ico'
if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed' }
$shared = @('/win32manifest:native\windows.manifest','/win32icon:build\Shixi.ico','/resource:build\Shixi.ico,Shixi.Prism.ico','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll','build\Version.g.cs')
. .\tools\BundleSpeech.ps1
$launchers = @('/r:Microsoft.CSharp.dll','installer\LauncherLinks.cs')
$app = $shared + $launchers + @('/resource:native\public.xml,public.xml','tools\VoicePacket.cs')
foreach ($ui in 'app.js','interpret.js','planner.js','scenery.js','bridge.js','options.css','index.html','style.css','recall.js','recall.css',
                'scenery.css','passage.js','passage.css','lake-dawn.webp','lake-day.webp','lake-dusk.webp','lake-night.webp') {
    $app += "/resource:ui\$ui,$ui"
}
foreach ($name in $dlls) { $app += "/r:build\app\$name" }
$app += @(Get-ChildItem -LiteralPath .\native -Filter '*.cs' -File | ForEach-Object {$_.FullName})
Invoke-ShixiCompiler /target:winexe /out:build\app\Shixi.exe @app
if ($Preview) {
    # A separate profile and instance, with self-update disabled. Never added to a release.
    $trial = Join-Path $PSScriptRoot 'build\preview'
    [void][IO.Directory]::CreateDirectory($trial)
    Invoke-ShixiCompiler /target:winexe /define:PREVIEW /out:build\preview\ShixiPreview.exe @app
    Copy-Item -LiteralPath 'native\Shixi.exe.config' -Destination (Join-Path $trial 'ShixiPreview.exe.config') -Force
    Copy-Item -LiteralPath 'docs\VoiceNotices.txt' -Destination $trial -Force
    foreach ($file in @('WebView2Loader.dll','LICENSE.txt')+$dlls+$voiceFiles) {
        $dest = Join-Path $trial $file
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
        Copy-Item -LiteralPath (Join-Path $payload $file) -Destination $dest -Force
    }
}
Write-Host "Shixi $version x64 compiled."
if ($Test) {
    Invoke-ShixiCompiler /target:exe /r:System.Web.Extensions.dll /out:build\StoreTests.exe native\PlannerStore.cs tests\StoreTests.cs
    Invoke-ShixiTest 'build\StoreTests.exe'
    Invoke-ShixiCompiler /target:exe /main:LocationTests /out:build\LocationTests.exe @app tests\LocationTests.cs
    Invoke-ShixiTest 'build\LocationTests.exe'
    Invoke-ShixiCompiler /target:exe /main:PreferencesTests /out:build\PreferencesTests.exe @app tests\PreferencesTests.cs
    Invoke-ShixiTest 'build\PreferencesTests.exe'
    Invoke-ShixiCompiler /target:exe /r:System.Web.Extensions.dll /out:build\UpdateTests.exe native\Updates.cs tests\UpdateTests.cs
    Copy-Item -LiteralPath (Join-Path $payload 'Shixi.exe.config') -Destination 'build\UpdateTests.exe.config' -Force
    Invoke-ShixiTest 'build\UpdateTests.exe'
    Invoke-ShixiCompiler /target:exe /r:System.Web.Extensions.dll /out:build\RepairSourceTests.exe native\Updates.cs installer\RepairSource.cs tests\RepairSourceTests.cs
    Invoke-ShixiTest 'build\RepairSourceTests.exe'
    Invoke-ShixiCompiler /target:exe /out:build\ShortcutTests.exe '/resource:build\Shixi.ico,Shixi.Prism.ico' @launchers tests\ShortcutTests.cs
    Invoke-ShixiTest 'build\ShortcutTests.exe'
    Write-Host "[test] Signed release transport with offline fixtures"
    & .\tests\SendUpdateTests.ps1
    Invoke-ShixiCompiler /target:exe /out:build\CaptureTests.exe native\VoiceCapture.cs tools\VoicePacket.cs tests\CaptureTests.cs
    Invoke-ShixiTest 'build\CaptureTests.exe'
    Invoke-ShixiCompiler /target:exe /out:build\SpeechTests.exe native\VoiceCapture.cs native\LocalSpeech.cs tools\VoicePacket.cs tests\SpeechTests.cs
    Write-Host "[test] Offline speech recognition"
    & .\build\SpeechTests.exe $payload
    if ($LASTEXITCODE -ne 0) { throw 'Offline recognition failed.' }
    if (Get-Command node -ErrorAction SilentlyContinue) {
        foreach ($spec in @('interpret','planner')) {
            Write-Host "[test] $spec"
            & node "tests/$spec.test.cjs"
            if ($LASTEXITCODE -ne 0) { throw "$spec tests failed" }
        }
    }
}
if (-not $AppOnly) {
    Write-Host "[build] Packaging installer and ZIP"
    $appZip = Join-Path $PSScriptRoot "dist\Shixi-$version-windows-x64.zip"
    Copy-Item -LiteralPath docs\VoiceNotices.txt -Destination $payload -Force
    # The uninstaller has a native icon but never renders the managed setup dialog.
    $removeArgs = @($shared | Where-Object { $_ -ne '/resource:build\Shixi.ico,Shixi.Prism.ico' })
    Invoke-ShixiCompiler /target:winexe /define:REMOVE_ONLY /r:System.IO.Compression.dll /out:build\app\Shixi.Remove.exe @removeArgs @launchers native\DataLocation.cs native\WindowChrome.cs installer\Setup.cs
    $wanted = @('Shixi.exe','Shixi.exe.config','WebView2Loader.dll','LICENSE.txt')+$dlls+$voiceFiles+@('VoiceNotices.txt','Shixi.Remove.exe')
    $package = [IO.Compression.ZipFile]::Open($appZip+'.new',[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach($name in $wanted) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($package,(Join-Path $payload $name),$name)
        }
    } finally { $package.Dispose() }
    Move-Item -LiteralPath ($appZip+'.new') -Destination $appZip -Force
    Invoke-ShixiCompiler /target:winexe '/r:System.IO.Compression.dll' "/resource:$appZip,package.zip" "/out:dist\ShixiSetup-$version.exe" @shared @launchers native\DataLocation.cs native\WindowChrome.cs installer\Setup.cs
    if ($Test) {
        Invoke-ShixiCompiler /define:INSTALL_TEST /target:exe /r:System.IO.Compression.dll "/resource:$appZip,package.zip" /out:build\InstallTests.exe @shared @launchers native\DataLocation.cs native\WindowChrome.cs installer\Setup.cs
        Invoke-ShixiTest 'build\InstallTests.exe'
    }
    Write-Host "Installer and ZIP created under dist."
    . .\tools\BundleIncremental.ps1
}
if ($Smoke) {
    Invoke-ShixiCompiler /target:exe /out:build\ChromeTests.exe @shared native\WindowChrome.cs tests\ChromeTests.cs
    Invoke-ShixiTest 'build\ChromeTests.exe'
    # Some Windows speech providers crash in non-interactive environments.
    # Neither the regular smoke build nor the shipping program loads System.Speech.
    $smokeArgs = @('/define:SMOKE')
    if ($WithSystemSpeech) {
        $speech = (Get-ChildItem -Path "$env:windir\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Recurse -Filter System.Speech.dll | Select-Object -First 1).FullName
        Invoke-ShixiCompiler /target:exe /define:SYNTH "/r:$speech" /out:build\SpeechSynthTests.exe native\VoiceCapture.cs native\LocalSpeech.cs tools\VoicePacket.cs tests\SpeechTests.cs tests\SpeechTestGuard.cs
        & .\build\SpeechSynthTests.exe $payload --allow-system-speech
        if ($LASTEXITCODE -ne 0) { throw 'Optional Windows speech test failed.' }
        $smokeArgs = @('/define:SMOKE;SYNTH', "/r:$speech", 'tests\SpeechTestGuard.cs')
    }
    Invoke-ShixiCompiler /target:exe /out:build\app\DesktopSmoke.exe @smokeArgs @app tests\DesktopSmoke.cs
    Copy-Item -LiteralPath 'native\Shixi.exe.config' -Destination 'build\app\DesktopSmoke.exe.config' -Force
    Invoke-ShixiTest 'build\app\DesktopSmoke.exe'
}
