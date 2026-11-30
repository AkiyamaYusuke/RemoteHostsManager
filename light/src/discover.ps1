# 局域网扫描：发现可远程（SSH / SMB / RDP）的设备
# 输出制表符分隔：name <TAB> hostname <TAB> ip <TAB> ports
# 由 RemoteHostsManager.exe 调用，结果会加入设备列表（默认不勾选）

$ErrorActionPreference = 'SilentlyContinue'

$self = @(Get-NetIPAddress -AddressFamily IPv4 |
          Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' -and $_.PrefixLength -ge 24 } |
          ForEach-Object { $_.IPAddress })

$nets = @()
foreach ($ip in $self) {
    $p = $ip.Split('.')
    $nets += "$($p[0]).$($p[1]).$($p[2])"
}
$nets = $nets | Select-Object -Unique

# 用 UDP 包唤醒 ARP 表
foreach ($net in $nets) {
    foreach ($i in 1..254) {
        $target = "$net.$i"
        if ($self -contains $target) { continue }
        try {
            $u = New-Object System.Net.Sockets.UdpClient
            $u.Send([byte[]](0), 1, $target, 9) | Out-Null
            $u.Close()
        } catch { }
    }
}
Start-Sleep -Milliseconds 900

function Test-Port([string]$ip, [int]$port, [int]$timeoutMs) {
    try {
        $c = New-Object System.Net.Sockets.TcpClient
        $a = $c.BeginConnect($ip, $port, $null, $null)
        if ($a.AsyncWaitHandle.WaitOne($timeoutMs)) {
            $c.EndConnect($a)
            $c.Close()
            return $true
        }
        $c.Close()
    } catch { }
    return $false
}

$neighbors = @(Get-NetNeighbor -AddressFamily IPv4 |
    Where-Object {
        $_.IPAddress -notlike '224.*' -and $_.IPAddress -notlike '239.*' -and
        $_.IPAddress -notlike '255.*' -and
        $_.LinkLayerAddress -and $_.LinkLayerAddress -ne '00-00-00-00-00-00' -and
        $_.State -ne 'Unreachable'
    } |
    Select-Object -ExpandProperty IPAddress -Unique)

foreach ($ip in $neighbors) {
    if ($self -contains $ip) { continue }

    $ports = @()
    foreach ($pt in 22, 445, 3389) {
        if (Test-Port $ip $pt 300) { $ports += $pt }
    }
    if ($ports.Count -eq 0) { continue }

    $name = ''
    $fqdn = ''

    # NetBIOS 名（Linux 装 samba/nmbd 时也有）
    $nb = & nbtstat -A $ip 2>$null
    foreach ($line in $nb) {
        if ($line -match '^\s*(\S{1,15})\s+<00>\s+UNIQUE') {
            $name = $Matches[1]
            break
        }
    }

    # 反向 DNS
    if (-not $name) {
        $ptr = Resolve-DnsName $ip -Type PTR -NoHostsFile -ErrorAction SilentlyContinue |
               Select-Object -First 1
        if ($ptr -and $ptr.NameHost) {
            $name = ($ptr.NameHost -split '\.')[0]
            $fqdn = $ptr.NameHost
        }
    }

    # mDNS .local 校验
    if ($name -and -not $fqdn) {
        $candidate = $name.ToLower() + '.local'
        $r = Resolve-DnsName $candidate -Type A -NoHostsFile -ErrorAction SilentlyContinue |
             Where-Object { $_.IPAddress -eq $ip } |
             Select-Object -First 1
        if ($r) { $fqdn = $candidate }
    }

    $mac = ''
    $nbNeighbor = Get-NetNeighbor -IPAddress $ip -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($nbNeighbor -and $nbNeighbor.LinkLayerAddress -and $nbNeighbor.LinkLayerAddress -ne '00-00-00-00-00-00') {
        $mac = $nbNeighbor.LinkLayerAddress
    }

    if (-not $name) { $name = "设备 $ip" }

    "$name`t$fqdn`t$ip`t$($ports -join ',')`t$mac"
}
