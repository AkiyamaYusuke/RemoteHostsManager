param(
    [Parameter(Mandatory = $true)][string]$Target,
    [string]$User = ""
)

# 采集单台设备的详情，输出 key=value：
#   IP / MAC / PORTS / SERVICES / RTT / SSH_BANNER / HOSTKEY / RDP_CERT / LAST_SEEN

$ErrorActionPreference = 'SilentlyContinue'

$ip = $Target
if ($Target -notmatch '^\d{1,3}(\.\d{1,3}){3}$') {
    $r = Resolve-DnsName $Target -Type A -NoHostsFile -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($r -and $r.IPAddress) { $ip = $r.IPAddress }
}
if (-not $ip -or $ip -notmatch '^\d{1,3}(\.\d{1,3}){3}$') {
    'ERROR=无法解析目标'
    exit 1
}
"IP=$ip"

$mac = ''
$n = Get-NetNeighbor -IPAddress $ip -ErrorAction SilentlyContinue | Select-Object -First 1
if ($n -and $n.LinkLayerAddress -and $n.LinkLayerAddress -ne '00-00-00-00-00-00') {
    $mac = $n.LinkLayerAddress
}
"MAC=$mac"

function Test-Port([string]$addr, [int]$port, [int]$timeoutMs) {
    try {
        $c = New-Object System.Net.Sockets.TcpClient
        $a = $c.BeginConnect($addr, $port, $null, $null)
        if ($a.AsyncWaitHandle.WaitOne($timeoutMs)) {
            $c.EndConnect($a)
            $c.Close()
            return $true
        }
        $c.Close()
    } catch { }
    return $false
}

function Get-ServiceName([int]$p) {
    switch ($p) {
        22    { 'SSH' }
        139   { 'NetBIOS' }
        445   { 'SMB' }
        3389  { 'RDP' }
        5900  { 'VNC' }
        5985  { 'WinRM' }
        5986  { 'WinRM-TLS' }
        default { "TCP$p" }
    }
}

$ports = @()
$services = @()
$rtt = ''
foreach ($p in 22, 445, 139, 3389, 5900, 5985, 5986) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $ok = Test-Port $ip $p 400
    $sw.Stop()
    if ($ok) {
        $ports += $p
        $services += (Get-ServiceName $p)
        if ($rtt -eq '') { $rtt = [string]$sw.ElapsedMilliseconds }
    }
}
"PORTS=$($ports -join ',')"
"SERVICES=$($services -join ',')"
"RTT=$rtt"

if ($ports -contains 22) {
    $banner = ''
    try {
        $c = New-Object System.Net.Sockets.TcpClient
        $c.Connect($ip, 22)
        $c.ReceiveTimeout = 2500
        $s = $c.GetStream()
        $buf = New-Object byte[] 256
        $n = $s.Read($buf, 0, $buf.Length)
        if ($n -gt 0) {
            $text = [System.Text.Encoding]::ASCII.GetString($buf, 0, $n)
            $banner = ($text -split "`n")[0].Trim()
        }
        $c.Close()
    } catch { }
    "SSH_BANNER=$banner"

    $fp = ''
    try {
        $ssh = Get-Command ssh -ErrorAction SilentlyContinue
        if ($ssh) {
            $tmp = Join-Path $env:TEMP ("rh_kh_" + [Guid]::NewGuid().ToString('N'))
            & $ssh.Source -o BatchMode=yes -o ConnectTimeout=3 -o StrictHostKeyChecking=accept-new `
                -o UserKnownHostsFile="$tmp" -o IdentitiesOnly=yes "nobody@$ip" exit 2>$null | Out-Null

            if (Test-Path $tmp) {
                $line = Get-Content $tmp | Select-Object -First 1
                if ($line -match '^\S+\s+(\S+)\s+(\S+)') {
                    $type = $Matches[1]
                    $b64 = $Matches[2]
                    $blob = [Convert]::FromBase64String($b64)
                    $sha = [System.Security.Cryptography.SHA256]::Create()
                    $hash = $sha.ComputeHash($blob)
                    $fp = $type + ' SHA256:' + ([Convert]::ToBase64String($hash).TrimEnd('='))
                }
                Remove-Item $tmp -Force -ErrorAction SilentlyContinue
            }
        }
    } catch { }
    "HOSTKEY=$fp"
}

if ($ports -contains 3389) {
    $subject = ''
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $tcp.Connect($ip, 3389)
        $ns = $tcp.GetStream()

        # 先发 RDP X.224 连接请求（请求 TLS），再握手取证书
        $req = [byte[]](0x03,0x00,0x00,0x13,0x0e,0xe0,0x00,0x00,0x00,0x00,0x00,
                        0x01,0x00,0x08,0x00,0x03,0x00,0x00,0x00)
        $ns.Write($req, 0, $req.Length)
        $ns.Flush()
        $resp = New-Object byte[] 19
        $null = $ns.Read($resp, 0, 19)

        $cb = [System.Net.Security.RemoteCertificateValidationCallback] {
            param($s, $cert, $chain, $errors)
            return $true
        }
        $ssl = New-Object System.Net.Security.SslStream($ns, $false, $cb)
        $ssl.AuthenticateAsClient($ip)
        if ($ssl.RemoteCertificate) { $subject = $ssl.RemoteCertificate.Subject }
        $ssl.Close()
        $tcp.Close()
    } catch { }
    "RDP_CERT=$subject"
}

# SSH 密钥可用性 + 精确系统版本（需要密钥登录成功）
$auth = ''
$authErr = ''
$os = ''
$kernel = ''

if ($ports -contains 22) {
    $pubKeys = @(Get-ChildItem (Join-Path $env:USERPROFILE '.ssh') -Filter 'id_*' -File -ErrorAction SilentlyContinue |
                 Where-Object { $_.Name -notlike '*.pub' })

    if ($pubKeys.Count -eq 0) {
        $auth = 'nokey'
        $authErr = '本机没有 SSH 私钥'
    }
    elseif ([string]::IsNullOrWhiteSpace($User)) {
        $auth = 'nouser'
        $authErr = '设备没有配置 SSH 用户'
    }
    else {
        $ssh = Get-Command ssh -ErrorAction SilentlyContinue
        if (-not $ssh) {
            $auth = 'nokey'
            $authErr = '找不到 ssh 客户端'
        }
        else {
            $tmp = Join-Path $env:TEMP ("rh_kh_" + [Guid]::NewGuid().ToString('N'))
            $remote = "echo RH_OK; cat /etc/os-release 2>/dev/null | grep '^PRETTY_NAME='; uname -r"
            $out = & $ssh.Source -o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=accept-new `
                   -o UserKnownHostsFile="$tmp" -o NumberOfPasswordPrompts=0 -o LogLevel=ERROR `
                   "$User@$ip" $remote 2>&1
            $code = $LASTEXITCODE
            $text = ($out | Out-String)

            if ($code -eq 0 -and $text -match 'RH_OK') {
                $auth = 'ok'
                foreach ($line in $out) {
                    if ("$line" -match '^PRETTY_NAME="?([^"]+)"?') { $os = $Matches[1].Trim() }
                }
                $k = @($out | Where-Object { "$_".Trim() -ne '' -and "$_" -notmatch '^PRETTY_NAME=' -and "$_".Trim() -ne 'RH_OK' })
                if ($k.Count -gt 0) { $kernel = "$($k[$k.Count - 1])".Trim() }
            }
            elseif ($text -match 'Permission denied \(publickey') {
                $auth = 'denied'
                $authErr = '密钥未被设备授权'
            }
            elseif ($text -match 'Connection refused') {
                $auth = 'refused'
                $authErr = '连接被拒绝'
            }
            elseif ($text -match 'timed out|Timeout') {
                $auth = 'timeout'
                $authErr = '连接超时'
            }
            else {
                $auth = 'fail'
                $authErr = (($out | Select-Object -First 1) -as [string])
            }

            Remove-Item $tmp -Force -ErrorAction SilentlyContinue
        }
    }
}
"SSH_AUTH=$auth"
"SSH_ERR=$authErr"
"OS=$os"
"KERNEL=$kernel"

"LAST_SEEN=$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')"
