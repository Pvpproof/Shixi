#Requires -Version 5.1
<#
.SYNOPSIS
验证、上传并发布已签名的时隙更新。
.EXAMPLE
.\tools\SendUpdate.ps1 -ReleaseDirectory '..\发行版\0.2.1\更新站点'
.EXAMPLE
.\tools\SendUpdate.ps1 -StatusOnly
.DESCRIPTION
-VerifyOnly 只核验本地文件，不读取 SSH 配置。
-StageOnly 上传并通过 HTTPS 核对安装包，保留原有的 latest.json。
发布配置默认为用户目录下的 .ssh\shixi-release\profile.json。
同目录下的 id_ed25519 和 known_hosts 只交给系统 OpenSSH 使用。
#>
[CmdletBinding(DefaultParameterSetName='Publish')]
param(
    [Parameter(Mandatory,ParameterSetName='Publish')]
    [Parameter(Mandatory,ParameterSetName='Stage')]
    [Parameter(Mandatory,ParameterSetName='Verify')]
    [ValidateNotNullOrEmpty()][string]$ReleaseDirectory,
    [Parameter(ParameterSetName='Publish')]
    [Parameter(ParameterSetName='Stage')]
    [Parameter(ParameterSetName='Status')]
    [string]$ProfilePath,
    [Parameter(Mandatory,ParameterSetName='Verify')][switch]$VerifyOnly,
    [Parameter(Mandatory,ParameterSetName='Status')][switch]$StatusOnly,
    [Parameter(Mandatory,ParameterSetName='Stage')][switch]$StageOnly
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:OS -ne 'Windows_NT') { throw '请在 Windows 上运行发布工具。' }
$shixiVersionPattern = '(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}'
$shixiUtf8 = [Text.UTF8Encoding]::new($false, $true)

function Resolve-ShixiLocalPath([string]$Value) {
    if ([string]::IsNullOrWhiteSpace($Value)) { throw '未指定本地路径。' }
    $path = [IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Value))
    if ($path -notmatch '\A[A-Za-z]:\\') { throw '请使用本机磁盘上的路径。' }
    return $path
}

function Read-ShixiSmallFile([string]$Path) {
    $file = [IO.File]::OpenRead($Path)
    try {
        if ($file.Length -lt 1 -or $file.Length -gt 32KB) { throw "文件为空或超过 32 KiB，已停止 $Path" }
        $reader = [IO.BinaryReader]::new($file)
        try { return ,$reader.ReadBytes([int]$file.Length) } finally { $reader.Dispose() }
    } finally { $file.Dispose() }
}

function ConvertFrom-ShixiObject([string]$Text, [string[]]$Fields) {
    if ($Text -notmatch '\A\s*\{' -or $Text -notmatch '\}\s*\z') { throw 'JSON 应为对象。' }
    # PowerShell 7.5+ can otherwise turn an ISO date in the notes into a DateTime.
    $opts = @{}
    if ((Get-Command ConvertFrom-Json).Parameters.ContainsKey('DateKind')) { $opts.DateKind = 'String' }
    $value = ConvertFrom-Json -InputObject $Text @opts
    $names = @($value.PSObject.Properties | ForEach-Object { $_.Name })
    if ($names.Count -ne $Fields.Count) { throw 'JSON 字段数量不符。' }
    foreach ($field in $Fields) {
        if ($names -cnotcontains $field) { throw "JSON 缺少字段 $field" }
    }
    return $value
}

function Read-ShixiOffer([byte[]]$Manifest) {
    # Match the native client's unsigned envelope. Authenticate the original
    # payload bytes before parsing any metadata, including the installer name.
    $fields = [regex]::Match($shixiUtf8.GetString($Manifest),
        '\A\s*\{\s*"payload"\s*:\s*"([A-Za-z0-9+/]+={0,2})"\s*,\s*"signature"\s*:\s*"([A-Za-z0-9+/]+={0,2})"\s*\}\s*\z')
    if (-not $fields.Success) { throw 'latest.json 格式无效。' }
    $payload = [Convert]::FromBase64String($fields.Groups[1].Value)
    $signature = [Convert]::FromBase64String($fields.Groups[2].Value)
    $publicPath = [IO.Path]::Combine([IO.Directory]::GetParent($PSScriptRoot).FullName, 'native', 'public.xml')
    $opts = [Security.Cryptography.CspParameters]::new(24)
    $opts.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey -bor [Security.Cryptography.CspProviderFlags]::NoPrompt
    $rsa = [Security.Cryptography.RSACryptoServiceProvider]::new($opts)
    try {
        $rsa.PersistKeyInCsp = $false
        $rsa.FromXmlString([IO.File]::ReadAllText($publicPath))
        if (-not $rsa.PublicOnly -or $rsa.KeySize -ne 3072 -or $signature.Length -ne 384 -or
            -not $rsa.VerifyData($payload, 'SHA256', $signature)) { throw '更新清单签名验证失败。' }
    } finally { $rsa.Dispose() }
    $offer = ConvertFrom-ShixiObject $shixiUtf8.GetString($payload) @('schema','version','size','sha256','notes')
    if ($offer.schema -isnot [string] -or $offer.schema -cne 'shixi.windows-x64.1' -or
        $offer.version -isnot [string] -or $offer.version -cnotmatch ('\A' + $shixiVersionPattern + '\z') -or
        ($offer.size -isnot [int] -and $offer.size -isnot [long]) -or $offer.size -lt 2 -or $offer.size -gt 256MB -or
        $offer.sha256 -isnot [string] -or $offer.sha256 -cnotmatch '\A[0-9a-f]{64}\z' -or
        $offer.notes -isnot [string] -or $offer.notes.Length -gt 2000 -or $offer.notes -match '[\x00-\x08\x0B\x0C\x0E-\x1F]') {
        throw '更新清单内容不符合 Windows 客户端要求。'
    }
    return $offer
}

function Read-ShixiConnection([string]$Path) {
    if (-not $Path) { $Path = [IO.Path]::Combine($env:USERPROFILE, '.ssh', 'shixi-release', 'profile.json') }
    $path = Resolve-ShixiLocalPath $Path
    $folder = [IO.Path]::GetDirectoryName($path)
    if ($folder -match '["%\r\n]|\$\{') { throw 'SSH 配置路径包含不支持的字符。' }
    $text = $shixiUtf8.GetString((Read-ShixiSmallFile $path)).TrimStart([char]0xFEFF)
    $config = ConvertFrom-ShixiObject $text @('host','user','baseUrl')
    $ip = $null
    if ($config.host -isnot [string] -or -not [Net.IPAddress]::TryParse($config.host, [ref]$ip) -or
        $ip.AddressFamily -ne [Net.Sockets.AddressFamily]::InterNetwork -or $ip.ToString() -cne $config.host -or
        $config.user -isnot [string] -or $config.user -cnotmatch '\A[A-Za-z_][A-Za-z0-9_-]{0,31}\z') {
        throw '请在发布配置中填写 IPv4 地址和 SSH 用户名。'
    }
    $site = $config.baseUrl
    $uri = $null
    if ($site -isnot [string] -or $site.Length -gt 512 -or
        $site -notmatch '\Ahttps://[A-Za-z0-9.-]+(?::[0-9]{1,5})?(?:/[A-Za-z0-9._~/-]*)?\z' -or
        $site -match '/\.{1,2}(?:/|\z)' -or
        -not [Uri]::TryCreate($site.TrimEnd('/') + '/', [UriKind]::Absolute, [ref]$uri) -or
        $uri.HostNameType -ne [UriHostNameType]::Dns -or $uri.IsLoopback -or $uri.Port -le 0 -or
        $uri.Host.IndexOf('.') -le 0 -or $uri.Host.EndsWith('.') -or $uri.Host -match '\.(?:local|localhost|internal|lan|home)\z') {
        throw 'baseUrl 应为公开 HTTPS 域名和目录，不能包含账号、参数或片段。'
    }
    $identity = [IO.Path]::Combine($folder, 'id_ed25519')
    $pins = [IO.Path]::Combine($folder, 'known_hosts')
    if (-not [IO.File]::Exists($identity) -or -not [IO.File]::Exists($pins)) {
        throw '发布配置目录缺少 id_ed25519 或 known_hosts。'
    }
    return [pscustomobject]@{Destination=($config.user + '@' + $config.host); Identity=$identity; Pins=$pins; Site=$uri}
}

function New-ShixiSshInfo($Connection, [ValidateSet('status','stage','publish')][string]$Operation) {
    $system = if ([Environment]::Is64BitOperatingSystem -and -not [Environment]::Is64BitProcess) { 'Sysnative' } else { 'System32' }
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = [IO.Path]::Combine($env:SystemRoot, $system, 'OpenSSH', 'ssh.exe')
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $options = @(
        '-F', 'NUL', '-T', '-o', 'BatchMode=yes', '-o', 'IdentitiesOnly=yes', '-o', 'IdentityAgent=none',
        '-o', 'PreferredAuthentications=publickey', '-o', 'StrictHostKeyChecking=yes',
        '-o', ('UserKnownHostsFile="' + $Connection.Pins.Replace('\','/') + '"'),
        '-o', 'GlobalKnownHostsFile=NUL', '-o', 'UpdateHostKeys=no', '-o', 'VerifyHostKeyDNS=no',
        '-o', 'ClearAllForwardings=yes', '-o', 'ForwardAgent=no', '-o', 'ForwardX11=no',
        '-o', 'PermitLocalCommand=no', '-o', 'ConnectTimeout=30', '-o', 'ConnectionAttempts=1',
        '-o', 'ServerAliveInterval=30', '-o', 'ServerAliveCountMax=6',
        '-i', $Connection.Identity.Replace('\','/'), $Connection.Destination, $Operation
    )
    # PS 5.1 lacks ProcessStartInfo.ArgumentList. Quote Windows argv and keep
    # inner quotes around the known_hosts path for OpenSSH's option parser.
    $info.Arguments = ($options | ForEach-Object { '"' + $_.Replace('"','\"') + '"' }) -join ' '
    return $info
}

function Invoke-ShixiSsh($Connection, [string]$Operation, [byte[]]$Header, [IO.Stream]$Package) {
    $proc = [Diagnostics.Process]::new()
    $started = $false
    try {
        $proc.StartInfo = New-ShixiSshInfo $Connection $Operation
        $started = $proc.Start()
        if (-not $started) { throw '无法启动系统 OpenSSH。' }
        $outTask = $proc.StandardOutput.ReadToEndAsync()
        $errTask = $proc.StandardError.ReadToEndAsync()
        # No PowerShell text pipe, BOM, CRLF conversion or buffering of the EXE.
        $pipe = $proc.StandardInput.BaseStream
        if ($Header -and -not $pipe.WriteAsync($Header, 0, $Header.Length).Wait(180000)) { throw '发送清单超时。' }
        if ($Package -and -not $Package.CopyToAsync($pipe, 256KB).Wait([TimeSpan]::FromHours(2))) {
            throw '上传安装包超时。'
        }
        $pipe.Close()
        if (-not $proc.WaitForExit(180000)) { throw "SSH $Operation 等待回执超时。" }
        $reply = $outTask.GetAwaiter().GetResult()
        $reason = $errTask.GetAwaiter().GetResult().Trim()
        if ($proc.ExitCode -ne 0) { throw "SSH $Operation 失败，退出码 $($proc.ExitCode)。$reason" }
        return [regex]::Replace($reply, '\r?\n\z', '')
    } finally {
        if ($started -and -not $proc.HasExited) {
            try { $proc.Kill() } catch { }
        }
        $proc.Dispose()
    }
}

function Get-ShixiPackageHash([IO.Stream]$Content, [int]$ExpectedSize) {
    $sha = [Security.Cryptography.SHA256]::Create()
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $buffer = [byte[]]::new(256KB)
    $total = 0
    try {
        while ($true) {
            if ($clock.Elapsed.TotalHours -ge 2) { throw '读取安装包超时。' }
            $n = $Content.Read($buffer, 0, [Math]::Min($buffer.Length, $ExpectedSize - $total + 1))
            if ($n -eq 0) { break }
            $total += $n
            if ($total -gt $ExpectedSize) { throw '安装包超出更新清单指定的大小。' }
            [void]$sha.TransformBlock($buffer, 0, $n, $buffer, 0)
        }
        if ($total -ne $ExpectedSize) { throw '安装包不完整。' }
        [void]$sha.TransformFinalBlock($buffer, 0, 0)
        return [BitConverter]::ToString($sha.Hash).Replace('-','').ToLowerInvariant()
    } finally { $sha.Dispose() }
}

function New-ShixiPublicRequest([Uri]$Address) {
    if ($Address.Scheme -cne 'https') { throw '只能核对 HTTPS 更新文件。' }
    $request = [Net.WebRequest]::CreateHttp($Address)
    $request.Method = 'GET'
    $request.AllowAutoRedirect = $false
    $request.AutomaticDecompression = [Net.DecompressionMethods]::None
    $request.UseDefaultCredentials = $false
    $request.Credentials = $null
    $request.CookieContainer = $null
    $request.Proxy = $null
    $request.CachePolicy = [Net.Cache.RequestCachePolicy]::new([Net.Cache.RequestCacheLevel]::NoCacheNoStore)
    $request.Timeout = 120000
    $request.ReadWriteTimeout = 180000
    return $request
}

function Get-ShixiPublicResponse([Uri]$Address) {
    if ($null -ne [Net.ServicePointManager]::ServerCertificateValidationCallback) {
        throw '当前会话覆盖了系统证书验证，请在新 PowerShell 会话中重试。'
    }
    $request = New-ShixiPublicRequest $Address
    try { return $request.GetResponse() }
    catch [Net.WebException] {
        if ($_.Exception.Response) { $_.Exception.Response.Close() }
        throw
    }
}

function Assert-ShixiPublicFile([Uri]$Address, [int]$Size, [string]$Hash, [byte[]]$Manifest) {
    $response = Get-ShixiPublicResponse $Address
    try {
        if ($response.StatusCode -ne [Net.HttpStatusCode]::OK -or
            $response.ResponseUri.AbsoluteUri -cne $Address.AbsoluteUri) { throw 'HTTPS 未直接返回目标文件。' }
        if ($response.ContentLength -ge 0 -and $response.ContentLength -ne $Size) { throw 'HTTPS 文件大小不符。' }
        $stream = $response.GetResponseStream()
        try {
            if ($Manifest) {
                $reader = [IO.BinaryReader]::new($stream)
                try { $remote = $reader.ReadBytes($Size + 1) } finally { $reader.Dispose() }
                if ([Convert]::ToBase64String($remote) -cne [Convert]::ToBase64String($Manifest)) {
                    throw '公网 latest.json 与本地已验签的原文件不一致，请立即核对发布状态。'
                }
            } elseif ((Get-ShixiPackageHash $stream $Size) -cne $Hash) {
                throw '公网安装包 SHA-256 不符，已停止发布。'
            }
        } finally { $stream.Dispose() }
    } finally { $response.Dispose() }
}

function Invoke-ShixiRelease([string]$Mode, [string]$Directory, [string]$ConfigPath) {
    if ($Mode -eq 'Status') {
        $connection = Read-ShixiConnection $ConfigPath
        $status = Invoke-ShixiSsh $connection 'status'
        if ($status -cnotmatch ('\ASHIXI ready (?:none|' + $shixiVersionPattern + ')\z')) {
            throw '服务器状态回执无效。'
        }
        return $status
    }

    $folder = Resolve-ShixiLocalPath $Directory
    $manifest = Read-ShixiSmallFile ([IO.Path]::Combine($folder, 'latest.json'))
    $offer = Read-ShixiOffer $manifest
    $name = 'ShixiSetup-' + $offer.version + '.exe'
    $stamp = $offer.version + ' ' + $offer.sha256
    # Keep the same read-only handle through staging; a file switched after
    # verification cannot be substituted for the signed installer.
    $file = [IO.File]::OpenRead([IO.Path]::Combine($folder, $name))
    try {
        if ($file.Length -ne $offer.size -or $file.ReadByte() -ne 77 -or $file.ReadByte() -ne 90) {
            throw '本地安装包大小或文件头不符。'
        }
        $file.Position = 0
        if ((Get-ShixiPackageHash $file $offer.size) -cne $offer.sha256) { throw '本地安装包 SHA-256 不符。' }
        if ($Mode -eq 'Verify') { return "SHIXI verified $stamp" }

        $connection = Read-ShixiConnection $ConfigPath
        $header = [Text.Encoding]::ASCII.GetBytes([Convert]::ToBase64String($manifest) + [char]10)
        $file.Position = 0
        Write-Output "本地验证通过，正在上传 $name"
        $staged = Invoke-ShixiSsh $connection 'stage' $header $file
        if ($staged -cne "SHIXI staged $stamp") { throw '服务器暂存回执与已验证的版本或摘要不符。' }
    } finally { $file.Dispose() }

    Write-Output '正在通过公开 HTTPS 地址核对安装包。'
    Assert-ShixiPublicFile -Address ([Uri]::new($connection.Site, $name)) -Size $offer.size -Hash $offer.sha256
    if ($Mode -eq 'Stage') { return $staged }

    Write-Output '安装包核对通过，正在发布并核对 latest.json。'
    $published = Invoke-ShixiSsh $connection 'publish' $header
    if ($published -cne "SHIXI published $stamp") { throw '发布回执不符，请检查服务器发布状态。' }
    Assert-ShixiPublicFile -Address ([Uri]::new($connection.Site, 'latest.json')) -Size $manifest.Length -Manifest $manifest
    return $published
}

Invoke-ShixiRelease $PSCmdlet.ParameterSetName $ReleaseDirectory $ProfilePath
