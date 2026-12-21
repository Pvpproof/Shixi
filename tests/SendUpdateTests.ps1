#Requires -Version 5.1
# Isolated release, ephemeral test signer and fake transports. No real profile,
# private key file, OpenSSH process, HTTP request or installer execution.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$script:checks = 0
function Confirm-ShixiTest([bool]$Passed, [string]$Label) {
    if (-not $Passed) { throw "FAIL $Label" }
    $script:checks++
}
function Confirm-ShixiRejected([scriptblock]$Action, [string]$Pattern) {
    $reason = ''
    try { & $Action | Out-Null } catch { $reason = $_.Exception.Message }
    Confirm-ShixiTest ($reason -match $Pattern) "expected rejection /$Pattern/, got '$reason'"
}
function Get-ShixiTestDigest([byte[]]$Data) {
    $algo = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($algo.ComputeHash($Data)).Replace('-','').ToLowerInvariant() }
    finally { $algo.Dispose() }
}
function New-ShixiTestEnvelope($Metadata) {
    $bytes = $encoding.GetBytes(($Metadata | ConvertTo-Json -Compress))
    $sig = $signer.SignData($bytes, 'SHA256')
    $envelope = [ordered]@{payload=[Convert]::ToBase64String($bytes);signature=[Convert]::ToBase64String($sig)}
    # Whitespace must survive transport verbatim, not JSON reserialization.
    return ,$encoding.GetBytes('  ' + ($envelope | ConvertTo-Json -Compress) + [char]10)
}
function Write-ShixiTestProfile([string]$Server='192.0.2.65', [string]$Account='shixi-deploy',
                                [string]$URL='https://updates.example.invalid/shixi/') {
    $doc = [ordered]@{host=$Server;user=$Account;baseUrl=$URL} | ConvertTo-Json -Compress
    [IO.File]::WriteAllText($fakeProfile, $doc, [Text.UTF8Encoding]::new($true))
}
function Confirm-ShixiCalls([string]$Steps) {
    $actual = $calls -join ','
    $calls.Clear()
    Confirm-ShixiTest ($actual -ceq $Steps) "expected '$Steps', got '$actual'"
}

$original = [IO.Path]::Combine([IO.Directory]::GetParent($PSScriptRoot).FullName, 'tools', 'SendUpdate.ps1')
$encoding = [Text.UTF8Encoding]::new($false, $true)
$tempParent = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
$testRoot = [IO.Path]::Combine($tempParent, 'ShixiSend-' + [Guid]::NewGuid().ToString('N'))
$fixture = [IO.Path]::Combine($testRoot, '隔离样本 01')
$fakeProfile = [IO.Path]::Combine($fixture, 'profile.json')
$declared = [IO.Path]::Combine($fixture, 'latest.json')
$packagePath = [IO.Path]::Combine($fixture, 'ShixiSetup-0.2.1.exe')
$localTool = [IO.Path]::Combine($testRoot, 'tools', 'SendUpdate.ps1')
$signer = $null
try {
    foreach ($dir in @($fixture, (Join-Path $testRoot 'tools'), (Join-Path $testRoot 'native'))) {
        [void][IO.Directory]::CreateDirectory($dir)
    }
    [IO.File]::Copy($original,$localTool)
    $opts = [Security.Cryptography.CspParameters]::new(24)
    $opts.Flags = [Security.Cryptography.CspProviderFlags]::CreateEphemeralKey -bor [Security.Cryptography.CspProviderFlags]::NoPrompt
    $signer = [Security.Cryptography.RSACryptoServiceProvider]::new(3072, $opts)
    $signer.PersistKeyInCsp = $false
    [IO.File]::WriteAllText((Join-Path $testRoot 'native\public.xml'), $signer.ToXmlString($false), $encoding)
    $sample = [byte[]]::new(512KB + 37)
    [Random]::new(27).NextBytes($sample)
    $sample[0]=77
    $sample[1]=90
    $digest = Get-ShixiTestDigest $sample
    $stamp = "0.2.1 $digest"
    $metadata = [ordered]@{schema='shixi.windows-x64.1';version='0.2.1';size=$sample.Length;sha256=$digest;notes='测试时汐'}
    $envelopeBytes = New-ShixiTestEnvelope $metadata
    [IO.File]::WriteAllBytes($declared, $envelopeBytes)
    [IO.File]::WriteAllBytes($packagePath, $sample)
    # Load helpers via the public offline path before any profile even exists.
    $checked = . $localTool -ReleaseDirectory $fixture -VerifyOnly
    Confirm-ShixiTest ($checked -ceq "SHIXI verified $stamp") 'offline verification'
    $bad = $envelopeBytes.Clone()
    $bad[30] = if ($bad[30] -eq 65) { 66 } else { 65 }
    Confirm-ShixiRejected { Read-ShixiOffer $bad } '签名'
    Confirm-ShixiRejected { Read-ShixiOffer $encoding.GetBytes('{}') } '格式'
    foreach ($entry in @(@('version','../1.2.3'),@('size','524325'),@('sha256',$digest.ToUpperInvariant()),@('notes',('a'*2001)))) {
        $copy = [ordered]@{}
        foreach ($keyName in $metadata.Keys) { $copy[$keyName] = $metadata[$keyName] }
        $copy[$entry[0]] = $entry[1]
        Confirm-ShixiRejected { Read-ShixiOffer (New-ShixiTestEnvelope $copy) } '清单内容'
    }
    Write-ShixiTestProfile
    Confirm-ShixiRejected { Read-ShixiConnection $fakeProfile } 'known_hosts'
    foreach ($fileName in @('id_ed25519','known_hosts')) {
        [IO.File]::WriteAllText((Join-Path $fixture $fileName), 'test placeholder', $encoding)
    }
    foreach ($url in @('http://updates.example.invalid/', 'https://wrong@updates.example.invalid/',
                       'https://updates.example.invalid/../', 'https://127.0.0.1/', 'https://example.invalid/?x=y')) {
        Write-ShixiTestProfile -URL $url
        Confirm-ShixiRejected { Read-ShixiConnection $fakeProfile } 'baseUrl'
    }
    Write-ShixiTestProfile -Server '192.0.2.65 -v'
    Confirm-ShixiRejected { Read-ShixiConnection $fakeProfile } 'IPv4'
    Write-ShixiTestProfile -Account '-oProxyCommand'
    Confirm-ShixiRejected { Read-ShixiConnection $fakeProfile } '用户名'
    Write-ShixiTestProfile
    $testConnection = Read-ShixiConnection $fakeProfile
    $info = New-ShixiSshInfo $testConnection 'stage'
    Confirm-ShixiTest ($info.FileName -match '\\(System32|Sysnative)\\OpenSSH\\ssh.exe\z') 'system OpenSSH'
    Confirm-ShixiTest (-not $info.UseShellExecute -and $info.RedirectStandardInput -and $info.RedirectStandardError -and
        $info.RedirectStandardOutput -and $info.CreateNoWindow) 'isolated stdio'
    foreach ($option in @('"-F" "NUL"','BatchMode=yes','IdentitiesOnly=yes','IdentityAgent=none',
            'StrictHostKeyChecking=yes','ClearAllForwardings=yes','GlobalKnownHostsFile=NUL',
            ('UserKnownHostsFile=\"' + $testConnection.Pins.Replace('\','/') + '\"'),
            'ForwardAgent=no','"shixi-deploy@192.0.2.65" "stage"')) {
        Confirm-ShixiTest $info.Arguments.Contains($option) "missing $option"
    }
    $request = New-ShixiPublicRequest $testConnection.Site
    Confirm-ShixiTest ($request.Method -ceq 'GET' -and -not $request.AllowAutoRedirect -and
        $null -eq $request.Proxy -and $null -eq $request.Credentials -and -not $request.UseDefaultCredentials -and
        $request.AutomaticDecompression -eq [Net.DecompressionMethods]::None) 'direct HTTPS'
    Confirm-ShixiRejected { New-ShixiPublicRequest ([Uri]'http://updates.example.invalid/') } 'HTTPS'

    # The fake child reads stdin to EOF and checks its full binary hash. It runs
    # this same PowerShell host, never ssh.exe. HTTPS bodies are memory streams.
    $calls = [Collections.Generic.List[string]]::new()
    $wireHeader = [Text.Encoding]::ASCII.GetBytes([Convert]::ToBase64String($envelopeBytes) + [char]10)
    $wire = [IO.MemoryStream]::new()
    $wire.Write($wireHeader,0,$wireHeader.Length)
    $wire.Write($sample,0,$sample.Length)
    $wireDigests = @{status=(Get-ShixiTestDigest ([byte[]]::new(0)));publish=(Get-ShixiTestDigest $wireHeader);
        stage=(Get-ShixiTestDigest $wire.ToArray())}
    $wire.Dispose()
    $responses = @{status='SHIXI ready none';stage="SHIXI staged $stamp";publish="SHIXI published $stamp"}
    $processBuilder = (Get-Item -LiteralPath 'Function:New-ShixiSshInfo').ScriptBlock
    $testExe = [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
    if ([IO.Path]::GetFileName($testExe) -notin @('pwsh.exe','powershell.exe')) { throw '请用 powershell.exe 或 pwsh.exe 运行测试。' }
    $fault = ''
    function New-ShixiSshInfo($Connection, [string]$Operation) {
        $info = & $processBuilder $Connection $Operation
        $info.FileName = $testExe
        $info.EnvironmentVariables['TEST_EXPECTED'] = $wireDigests[$Operation]
        $info.EnvironmentVariables['TEST_REPLY'] = $responses[$Operation]
        $info.EnvironmentVariables['TEST_EXIT'] = if ($fault -eq 'ssh') { '17' } else { '0' }
        $info.Arguments = '-NoLogo -NoProfile -NonInteractive -Command "$sha=[Security.Cryptography.SHA256]::Create(); $actual=[BitConverter]::ToString($sha.ComputeHash([Console]::OpenStandardInput())).Replace([string][char]45,[string]::Empty).ToLowerInvariant(); if ($actual -cne $env:TEST_EXPECTED) { exit 88 }; [Console]::Out.WriteLine($env:TEST_REPLY); exit ([int]$env:TEST_EXIT)"'
        $calls.Add($Operation)
        return $info
    }
    function Get-ShixiPublicResponse([Uri]$Address) {
        $name = $Address.Segments[-1]
        $calls.Add($name)
        $isJson = $name -ceq 'latest.json'
        if (-not $isJson -and $name -cne 'ShixiSetup-0.2.1.exe') { throw 'wrong path' }
        if ($Address.AbsoluteUri -cne ('https://updates.example.invalid/shixi/'+$name)) { throw 'wrong base URL' }
        $body = if ($isJson) { ,$envelopeBytes.Clone() } else { ,$sample.Clone() }
        $length = -1
        $code = [Net.HttpStatusCode]::OK
        $actualUri = $Address
        switch ($fault) {
            'redirect' { $code = [Net.HttpStatusCode]::Found }
            'changed' { $actualUri = [Uri]'https://other.example.invalid/' }
            'length' { $length = $body.Length + 1 }
            'truncated' { $body = [byte[]]::new(7) }
            'oversize' { $body = [byte[]]::new($body.Length+1) }
            'hash' { $body[5] = $body[5] -bxor 1 }
            'latest' { if ($isJson) { $body[0] = 9 } }
        }
        $fake = [pscustomobject]@{StatusCode=$code;ContentLength=$length;ResponseUri=$actualUri;Data=$body}
        Add-Member -InputObject $fake -MemberType ScriptMethod -Name GetResponseStream -Value { return [IO.MemoryStream]::new($this.Data) }
        Add-Member -InputObject $fake -MemberType ScriptMethod -Name Dispose -Value {}
        return $fake
    }
    $runFake = { param($Mode) Invoke-ShixiRelease $Mode $fixture $fakeProfile }
    Confirm-ShixiTest ((& $runFake 'Status') -ceq 'SHIXI ready none') 'status only'
    $responses.status = 'SHIXI ready 0.2.1'
    Confirm-ShixiTest ((& $runFake 'Status') -ceq 'SHIXI ready 0.2.1') 'version status'
    $responses.status = 'SHIXI ready 0.2.1 extra'
    Confirm-ShixiRejected { & $runFake 'Status' } '状态回执'
    Confirm-ShixiCalls 'status,status,status'
    $damaged = $sample.Clone()
    $damaged[31] = $damaged[31] -bxor 1
    [IO.File]::WriteAllBytes($packagePath, $damaged)
    Confirm-ShixiRejected { & $runFake 'Publish' } '本地安装包 SHA-256'
    [IO.File]::WriteAllBytes($packagePath, [byte[]]::new(2))
    Confirm-ShixiRejected { & $runFake 'Publish' } '大小或文件头'
    [IO.File]::WriteAllBytes($packagePath, $sample)
    Confirm-ShixiCalls ''

    $result = @(& $runFake 'Stage')
    Confirm-ShixiTest ($result[-1] -ceq $responses.stage) 'staged without promotion'
    Confirm-ShixiCalls 'stage,ShixiSetup-0.2.1.exe'
    $result = @(& $runFake 'Publish')
    Confirm-ShixiTest ($result[-1] -ceq $responses.publish) 'published after both checks'
    Confirm-ShixiCalls 'stage,ShixiSetup-0.2.1.exe,publish,latest.json'
    $fault = 'ssh'
    Confirm-ShixiRejected { & $runFake 'Publish' } '退出码 17'
    Confirm-ShixiCalls 'stage'
    $fault = ''
    $responses.stage = "SHIXI staged 0.2.0 $digest"
    Confirm-ShixiRejected { & $runFake 'Publish' } '暂存回执'
    Confirm-ShixiCalls 'stage'
    $responses.stage = "SHIXI staged $stamp"
    foreach ($condition in @('redirect','changed','length','hash','truncated','oversize')) {
        $fault = $condition
        Confirm-ShixiRejected { & $runFake 'Publish' } 'HTTPS|SHA-256|安装包不完整|超出'
        Confirm-ShixiCalls 'stage,ShixiSetup-0.2.1.exe'
    }
    $fault = ''
    $responses.publish = "SHIXI published $stamp extra"
    Confirm-ShixiRejected { & $runFake 'Publish' } '发布回执'
    Confirm-ShixiCalls 'stage,ShixiSetup-0.2.1.exe,publish'
    $responses.publish = "SHIXI published $stamp"
    $fault = 'latest'
    Confirm-ShixiRejected { & $runFake 'Publish' } '公网 latest.json'
    Confirm-ShixiCalls 'stage,ShixiSetup-0.2.1.exe,publish,latest.json'
    Write-Output "PASS SendUpdate ($($PSVersionTable.PSVersion)) $checks offline checks"
} finally {
    if ($null -ne $signer) { $signer.Dispose() }
    $target = [IO.Path]::GetFullPath($testRoot)
    if ([IO.Path]::GetDirectoryName($target) -ceq $tempParent -and
        [IO.Path]::GetFileName($target) -cmatch '\AShixiSend-[0-9a-f]{32}\z' -and [IO.Directory]::Exists($target)) {
        Remove-Item -LiteralPath $target -Recurse -Force
    }
}
