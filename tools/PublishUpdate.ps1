#Requires -Version 5.1
<#
只在维护者的 Windows 电脑上使用。生成密钥和生成静态发布文件均不需要网络。
示例和迁移说明见 docs/更新部署.md。
#>
[CmdletBinding(DefaultParameterSetName='Publish')]
param(
    [Parameter(Mandatory,ParameterSetName='Create')][switch]$GenerateKey,
    [Parameter(Mandatory)][string]$KeyDirectory,
    [Parameter(Mandatory,ParameterSetName='Publish')][string]$Installer,
    [Parameter(Mandatory,ParameterSetName='Publish')][string]$OutputDirectory,
    [Parameter(Mandatory,ParameterSetName='Publish')]
    [ValidatePattern('\A(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\z')]
    [string]$Version,
    [Parameter(ParameterSetName='Publish')][AllowEmptyString()][ValidateLength(0,2000)][string]$Notes = ''
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw '请在 Windows 上运行发行工具。' }
if ($PSVersionTable.PSVersion.Major -le 5) { Add-Type -AssemblyName System.Security }

function Get-ShixiFullPath([string]$Value) {
    if ([string]::IsNullOrWhiteSpace($Value)) { throw '未指定路径。' }
    return [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Value)).TrimEnd('\')
}
function Test-ShixiChildPath([string]$Child, [string]$Parent) {
    return ($Child + '\').StartsWith($Parent + '\', [StringComparison]::OrdinalIgnoreCase)
}
function Write-ShixiNewFile([string]$Path, [byte[]]$Bytes) {
    $stream = [IO.File]::Open($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $stream.Write($Bytes, 0, $Bytes.Length)
        $stream.Flush($true)
    } finally { $stream.Dispose() }
}

$keys = Get-ShixiFullPath $KeyDirectory
$root = [IO.Directory]::GetParent($PSScriptRoot).FullName
if ((Test-ShixiChildPath $keys $root) -or ($keys -notmatch '\A[A-Za-z]:\\.+')) {
    throw '请使用源代码仓库外的本机专用密钥目录。'
}
$publicPath = [IO.Path]::Combine($keys, 'public.xml')
$privatePath = [IO.Path]::Combine($keys, 'signing-key.dpapi')
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$scope = [Security.Cryptography.DataProtectionScope]::CurrentUser
$csp = [Security.Cryptography.CspParameters]::new(24)
$csp.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey -bor [Security.Cryptography.CspProviderFlags]::NoPrompt
$rsa = [Security.Cryptography.RSACryptoServiceProvider]::new(3072, $csp)
$rsa.PersistKeyInCsp = $false
$raw = $null
try {
    if ($GenerateKey) {
        if ([Environment]::UserName -like 'CodexSandbox*') { throw '请使用将来负责发布的 Windows 账号生成密钥。' }
        if ([IO.File]::Exists($publicPath) -or [IO.File]::Exists($privatePath)) { throw '此目录已有密钥，已停止，未覆盖原文件。' }
        $raw = $rsa.ExportCspBlob($true)
        $protectedKey = [Security.Cryptography.ProtectedData]::Protect($raw, $null, $scope)
        $publicXml = $rsa.ToXmlString($false)
        [void][IO.Directory]::CreateDirectory($keys)
        Write-ShixiNewFile $privatePath $protectedKey
        Write-ShixiNewFile $publicPath $utf8.GetBytes($publicXml)
        Write-Output ('请将此公钥嵌入应用：' + $publicPath)
        Write-Output '私钥已使用当前 Windows 用户的 DPAPI 保护。请在本机做好备份。'
        return
    }

    $outDir = Get-ShixiFullPath $OutputDirectory
    $source = Get-ShixiFullPath $Installer
    if ((Test-ShixiChildPath $keys $outDir) -or (Test-ShixiChildPath $outDir $keys) -or (Test-ShixiChildPath $source $keys)) {
        throw '安装包、发布目录和密钥目录必须分开存放。'
    }
    if ([IO.Path]::GetExtension($source) -ine '.exe') { throw '请选择正式的 .exe 安装包。' }
    if ($Notes -match '[\x00-\x08\x0B\x0C\x0E-\x1F]') { throw '更新说明中包含不可见控制字符。' }
    $raw = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($privatePath), $null, $scope)
    $rsa.ImportCspBlob($raw)
    if ($rsa.PublicOnly -or $rsa.KeySize -ne 3072 -or $rsa.ToXmlString($false) -cne [IO.File]::ReadAllText($publicPath).Trim()) {
        throw '签名密钥与公钥不匹配。'
    }
    $filename = 'ShixiSetup-' + $Version + '.exe'
    $package = [IO.Path]::Combine($outDir, $filename)
    $manifest = [IO.Path]::Combine($outDir, 'latest.json')
    if ([IO.File]::Exists($manifest) -or [IO.File]::Exists($package)) { throw '发布目录中已有目标文件，请为此版本指定新目录。' }
    $inputStream = [IO.File]::OpenRead($source)
    try {
        $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($source)
        if ($info.ProductName -cne 'Shixi' -or $info.FileVersion -cne ($Version + '.0')) {
            throw '安装程序的产品名或文件版本与指定的发行版本不符。'
        }
        if ($info.Comments -ceq 'Shixi incremental setup') {
            if ($Notes -cnotmatch '\A增量更新(\r?\n|\z)') {
                $Notes = ("增量更新" + [char]10 + $Notes).TrimEnd()
            }
            if ($Notes.Length -gt 2000) { throw '包含「增量更新」首行的更新说明不能超过 2000 个字符。' }
        } elseif ($Notes -cmatch '\A增量更新(\r?\n|\z)') {
            throw '完整安装包不能标记为增量更新。'
        }
        if ($info.Comments -ceq 'Shixi test setup') { throw '测试安装包不能用于发布。' }
        $byteLength = $inputStream.Length
        if ($byteLength -lt 2 -or $byteLength -gt 256MB -or $inputStream.ReadByte() -ne 77 -or $inputStream.ReadByte() -ne 90) {
            throw '安装包应为有效的 Windows 程序且不超过 256 MiB。'
        }
        $inputStream.Position = 0
        $sha = [Security.Cryptography.SHA256]::Create()
        try { $hash = [BitConverter]::ToString($sha.ComputeHash($inputStream)).Replace('-','').ToLowerInvariant() }
        finally { $sha.Dispose() }
        $metadata = [ordered]@{schema='shixi.windows-x64.1';version=$Version;size=$byteLength;sha256=$hash;notes=$Notes}
        $payload = $utf8.GetBytes(($metadata | ConvertTo-Json -Compress))
        $signature = $rsa.SignData($payload, 'SHA256')
        if (-not $rsa.VerifyData($payload,'SHA256',$signature)) { throw '签名自检未通过。' }
        $envelope = [ordered]@{payload=[Convert]::ToBase64String($payload);signature=[Convert]::ToBase64String($signature)}
        $metadataBytes = $utf8.GetBytes(($envelope | ConvertTo-Json -Compress))
        if ($metadataBytes.Length -gt 32KB) { throw '更新说明编码后超过限制，请缩短后重试。' }
        [void][IO.Directory]::CreateDirectory($outDir)
        $copy = [IO.File]::Open($package, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try {
            $inputStream.Position = 0
            $inputStream.CopyTo($copy)
            $copy.Flush($true)
        } finally { $copy.Dispose() }
        Write-ShixiNewFile $manifest $metadataBytes
    } finally { $inputStream.Dispose() }
    Write-Output ('先上传 ' + $filename + '，再原子替换 latest.json。')
    Write-Output ('发布目录 ' + $outDir)
} finally {
    if ($null -ne $raw) { [Array]::Clear($raw, 0, $raw.Length) }
    $rsa.Dispose()
}
