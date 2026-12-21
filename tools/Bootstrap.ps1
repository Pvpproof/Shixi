# Dot-source only from the incremental packager. Keep the user-facing setup
# independent of the CLR, including on PCs where the runtime is missing.
function New-ShixiBootstrap {
    param([string]$Destination,[string]$Site,[long]$DownloadBytes,[bool]$ForRelease)

    $name = 'zig-x86_64-windows-0.14.1'
    $sha = '554f5378228923ffd558eac35e21af020c73789d87afeabf4bfd16f2e6feed2c'
    # The 82 MB official archive can take over four minutes on Windows runners.
    # Allow a slow, active transfer. Get-ShixiArtifact still detects stalls,
    # verifies the pinned hash and only reuses a verified local archive.
    $archive = Get-ShixiArtifact ($name+'.zip') $sha @("https://ziglang.org/download/0.14.1/$name.zip") 480
    $zig = Join-Path (Get-Item -LiteralPath '.deps').FullName "$name\zig.exe"
    if (-not (Test-Path -LiteralPath $zig -PathType Leaf)) {
        & "$env:SystemRoot\System32\tar.exe" -xf $archive -C .deps
        if ($LASTEXITCODE -ne 0) { throw 'Could not extract the native compiler' }
    }
    if (($Site -cnotmatch '\A[A-Za-z0-9.-]+(:[0-9]+)?\z') -or $DownloadBytes -lt 1 -or $DownloadBytes -gt 256MB) {
        throw 'Invalid bootstrap disclosure'
    }
    $dir = (Get-Item -LiteralPath build).FullName
    $amount = [Math]::Ceiling($DownloadBytes / 1MB)
    $numbers = $version.Replace('.',',')+',0'
    $comment = if ($ForRelease) { 'Shixi incremental setup' } else { 'Shixi test setup' }
    $header = @"
#define SX_HOST L"$Site"
#define SX_VERSION L"$version"
#define SX_MIB $amount
#define SX_NUMERIC $numbers
#define SX_FILEVERSION "$version.0"
#define SX_DESCRIPTION "$comment"
"@
    [IO.File]::WriteAllText((Join-Path $dir 'SetupInfo.h'),$header,[Text.Encoding]::ASCII)
    $src = [IO.File]::ReadAllText((Join-Path (Get-Location).Path 'installer\Bootstrap.rc'))
    [IO.File]::WriteAllText((Join-Path $dir 'Setup.rc'),$header+[Environment]::NewLine+$src,[Text.Encoding]::ASCII)
    $oldGlobal = $env:ZIG_GLOBAL_CACHE_DIR
    $oldLocal = $env:ZIG_LOCAL_CACHE_DIR
    try {
        $env:ZIG_GLOBAL_CACHE_DIR = Join-Path $dir 'zig-global'
        $env:ZIG_LOCAL_CACHE_DIR = Join-Path $dir 'zig-local'
        $cc = @('cc','-target','x86_64-windows-gnu','-Os','-s','-std=c11','-DUNICODE','-D_UNICODE',
            '-D_WIN32_WINNT=0x0a00','-Wall','-Wextra','-Werror','-Wno-unused-command-line-argument','-Ibuild')
        $libs = @('-lcomctl32','-luser32','-lshell32','-ladvapi32','-lole32','-luuid','-lwinhttp','-lwintrust','-lcrypt32','-lversion')
        & $zig rc /fo build/Bootstrap.res build/Setup.rc
        if ($LASTEXITCODE -ne 0) { throw 'Compiling Windows setup resources failed' }
        & $zig @cc -municode -mwindows installer/Bootstrap.c installer/Prerequisites.c build/Bootstrap.res @libs -o $Destination
        if ($LASTEXITCODE -ne 0) { throw 'Compiling the native setup failed' }
        $info = (Get-Item -LiteralPath $Destination).VersionInfo
        if ($info.Comments -cne $comment -or $info.FileVersion -cne "$version.0" -or $info.ProductName -cne 'Shixi') {
            throw 'Invalid native setup metadata'
        }
        if ($Test) {
            & $zig @cc tests/BootstrapTests.c -o build/BootstrapTests.exe
            if ($LASTEXITCODE -ne 0) { throw 'Compiling runtime tests failed' }
            Invoke-ShixiTest 'build\BootstrapTests.exe'
            & $zig @cc tests/PrerequisitesTests.c @libs -o build/PrerequisitesTests.exe
            if ($LASTEXITCODE -ne 0) { throw 'Compiling prerequisite tests failed' }
            Invoke-ShixiTest 'build\PrerequisitesTests.exe'
        }
    } finally {
        $env:ZIG_GLOBAL_CACHE_DIR = $oldGlobal
        $env:ZIG_LOCAL_CACHE_DIR = $oldLocal
    }
}
