#Requires -Version 5.1
[CmdletBinding()]
param([switch]$Test, [switch]$Smoke, [switch]$AppOnly)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location -LiteralPath $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {throw 'The Windows .NET Framework 4.8 compiler is required.'}
function Invoke-ShixiCompiler {
    & $compiler '/nologo' '/codepage:65001' '/platform:x64' '/optimize+' '/warn:4' @args
    if ($LASTEXITCODE -ne 0) {throw "Build failed ($LASTEXITCODE)."}
}
function Invoke-ShixiTest ([string]$target) {
    & $target
    if ($LASTEXITCODE -ne 0) {throw "Test failed: $target"}
}
foreach ($dir in @('.deps','build','dist','build/app')) {
    New-Item -ItemType Directory -Path $dir -Force | Out-Null
}
$version = (Get-Content -LiteralPath 'version.txt' -Raw).Trim()
if ($version -notmatch '\A\d{1,5}\.\d{1,5}\.\d{1,5}\z') { throw 'Invalid version' }
$webview = '1.0.4402.50'
$expected = 'CE932A5FC2E49A050839434EEC3D31F8FF0B7CB8E2FFCC79CB541B256F4B1F2B'
$file = Join-Path $PSScriptRoot '.deps\webview2.nupkg'
if (-not (Test-Path -LiteralPath $file)) {
    $uri = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$webview/microsoft.web.webview2.$webview.nupkg"
    Invoke-WebRequest -Uri $uri -UseBasicParsing -OutFile ($file+'.part') -TimeoutSec 150
    Move-Item -LiteralPath ($file+'.part') -Destination $file
}
if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $expected) {throw 'Unexpected WebView2 SDK checksum'}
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
Invoke-ShixiCompiler /target:exe /out:build\Icon.exe /reference:System.Drawing.dll tools\Icon.cs
& .\build\Icon.exe 'build\Shixi.ico'
if ($LASTEXITCODE -ne 0) { throw 'Icon generation failed' }
$shared = @('/win32manifest:native\windows.manifest','/win32icon:build\Shixi.ico','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll','build\Version.g.cs')
. .\tools\BundleSpeech.ps1
$app = $shared + @('/resource:native\public.xml,public.xml')
foreach ($ui in 'app.js','interpret.js','planner.js','scenery.js','bridge.js','options.css','index.html','style.css') { $app += "/resource:ui\$ui,$ui" }
foreach ($name in $dlls) { $app += "/r:build\app\$name" }
$app += @(Get-ChildItem -LiteralPath .\native -Filter '*.cs' -File | ForEach-Object {$_.FullName})
Invoke-ShixiCompiler /target:winexe /out:build\app\Shixi.exe @app
Write-Host "Shixi $version x64 compiled."
if ($Test) {
    Invoke-ShixiCompiler /target:exe /r:System.Web.Extensions.dll /out:build\StoreTests.exe native\PlannerStore.cs tests\StoreTests.cs
    Invoke-ShixiTest 'build\StoreTests.exe'
    Invoke-ShixiCompiler /target:exe /r:System.Web.Extensions.dll /out:build\UpdateTests.exe native\Updates.cs tests\UpdateTests.cs
    Invoke-ShixiTest 'build\UpdateTests.exe'
    Invoke-ShixiCompiler /target:exe /out:build\CaptureTests.exe native\VoiceCapture.cs tests\CaptureTests.cs
    Invoke-ShixiTest 'build\CaptureTests.exe'
    Invoke-ShixiCompiler /target:exe /out:build\SpeechTests.exe native\VoiceCapture.cs native\LocalSpeech.cs tests\SpeechTests.cs
    & .\build\SpeechTests.exe $payload
    if ($LASTEXITCODE -ne 0) { throw 'Offline recognition failed.' }
    if (Get-Command node -ErrorAction SilentlyContinue) {
        foreach ($spec in @('interpret','planner')) {
            & node "tests/$spec.test.cjs"
            if ($LASTEXITCODE -ne 0) { throw "$spec tests failed" }
        }
    }
}
if (-not $AppOnly) {
    $appZip = Join-Path $PSScriptRoot "dist\Shixi-$version-windows-x64.zip"
    Copy-Item -LiteralPath docs\VoiceNotices.txt -Destination $payload -Force
    Invoke-ShixiCompiler /target:winexe /define:REMOVE_ONLY /r:Microsoft.CSharp.dll /r:System.IO.Compression.dll /out:build\app\Shixi.Remove.exe @shared native\WindowChrome.cs installer\Setup.cs
    $wanted = @('Shixi.exe','Shixi.exe.config','WebView2Loader.dll','LICENSE.txt')+$dlls+$voiceFiles+@('VoiceNotices.txt','Shixi.Remove.exe')
    $package = [IO.Compression.ZipFile]::Open($appZip+'.new',[IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach($name in $wanted) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($package,(Join-Path $payload $name),$name)
        }
    } finally { $package.Dispose() }
    Move-Item -LiteralPath ($appZip+'.new') -Destination $appZip -Force
    Invoke-ShixiCompiler /target:winexe '/r:System.IO.Compression.dll' '/r:Microsoft.CSharp.dll' "/resource:$appZip,package.zip" "/out:dist\ShixiSetup-$version.exe" @shared native\WindowChrome.cs installer\Setup.cs
    if ($Test) {
        Invoke-ShixiCompiler /define:INSTALL_TEST /target:exe /r:System.IO.Compression.dll "/resource:$appZip,package.zip" /out:build\InstallTests.exe @shared native\WindowChrome.cs installer\Setup.cs
        Invoke-ShixiTest 'build\InstallTests.exe'
    }
    Write-Host "Installer and ZIP created under dist."
}
if ($Smoke) {
    Invoke-ShixiCompiler /target:exe /out:build\ChromeTests.exe @shared native\WindowChrome.cs tests\ChromeTests.cs
    Invoke-ShixiTest 'build\ChromeTests.exe'
    $speech = (Get-ChildItem -Path "$env:windir\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Recurse -Filter System.Speech.dll | Select-Object -First 1).FullName
    Invoke-ShixiCompiler /target:exe /define:SYNTH "/r:$speech" /out:build\SpeechSynthTests.exe native\VoiceCapture.cs native\LocalSpeech.cs tests\SpeechTests.cs
    & .\build\SpeechSynthTests.exe $payload
    if ($LASTEXITCODE -ne 0) { throw 'Speech test failed.' }
    Invoke-ShixiCompiler /define:SMOKE /target:exe "/r:$speech" /out:build\app\DesktopSmoke.exe @app tests\DesktopSmoke.cs
    Copy-Item -LiteralPath 'native\Shixi.exe.config' -Destination 'build\app\DesktopSmoke.exe.config' -Force
    Invoke-ShixiTest 'build\app\DesktopSmoke.exe'
}
