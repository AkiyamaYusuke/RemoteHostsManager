param(
    [string]$DevicesPath = (Join-Path $PSScriptRoot 'devices.tsv'),
    [string]$HostsPath   = "$env:windir\System32\drivers\etc\hosts",
    [string]$LogPath     = (Join-Path $PSScriptRoot 'update-hosts.log')
)

# 确保日志目录存在（日志跟着 exe 走：dist 运行时在 dist\logs）
$logDir = Split-Path -Parent $LogPath
if ($logDir -and -not (Test-Path $logDir)) {
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
}

# 多设备版：读取 devices.tsv，逐个解析启用设备的真实 IP 并更新 hosts。
# devices.tsv 列：name  hostname  alias  user  enabled  lastIp  lastResult

$marker        = "# auto-discovered by RemoteHostsManager"
$maxAttempts   = 3
$retryDelaySec = 2

function Write-Log([string]$msg) {
    try {
        "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')  $msg" |
            Out-File -FilePath $LogPath -Append -Encoding utf8
    } catch { }
}

function Test-UsableIp([string]$ip) {
    if ($ip -notmatch '^\d{1,3}(\.\d{1,3}){3}$') { return $false }
    $o = @($ip.Split('.') | ForEach-Object { [int]$_ })
    if (($o | Where-Object { $_ -gt 255 }).Count -gt 0) { return $false }
    if ($o[0] -eq 0 -or $o[0] -eq 127 -or $o[0] -eq 255) { return $false }
    if ($o[0] -eq 198 -and $o[1] -eq 18) { return $false }    # Clash/Mihomo fake-ip
    if ($o[0] -eq 169 -and $o[1] -eq 254) { return $false }   # link-local
    return ($o[0] -eq 10) -or
           ($o[0] -eq 192 -and $o[1] -eq 168) -or
           ($o[0] -eq 172 -and $o[1] -ge 16 -and $o[1] -le 31)
}

function Get-GatewaySubnetPrefix {
    try {
        $r = Get-NetRoute -DestinationPrefix '0.0.0.0/0' -AddressFamily IPv4 -ErrorAction Stop |
            Sort-Object { [int]$_.RouteMetric + [int]$_.InterfaceMetric } |
            Select-Object -First 1
        if ($r -and $r.NextHop -match '^(\d+\.\d+\.\d+)\.\d+$') { return $Matches[1] + '.' }
    } catch { }
    return $null
}

function Get-LocalAddresses {
    try {
        return @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
                 Where-Object { $_.IPAddress -notlike '127.*' } |
                 ForEach-Object { $_.IPAddress })
    } catch { return @() }
}

function Resolve-NameNoHosts([string]$name) {
    try {
        return @(Resolve-DnsName $name -Type A -NoHostsFile -ErrorAction Stop |
                 Where-Object { $_.IPAddress } |
                 ForEach-Object { $_.IPAddress })
    } catch {
        return @()
    }
}

function Resolve-TargetIp([string]$fqdn, [string]$shortName) {
    $gwPrefix = Get-GatewaySubnetPrefix
    $localIps = Get-LocalAddresses

    for ($attempt = 1; $attempt -le $maxAttempts; $attempt++) {
        $names = @()
        if ($fqdn      -and $fqdn      -notlike '<*') { $names += $fqdn }
        if ($shortName -and $shortName -notlike '<*' -and $names -notcontains $shortName) { $names += $shortName }

        foreach ($n in $names) {
            $all = @(Resolve-NameNoHosts $n | Select-Object -Unique)
            $ok  = @($all | Where-Object { (Test-UsableIp $_) -and ($localIps -notcontains $_) })

            if ($ok.Count -gt 0) {
                if ($gwPrefix) {
                    $same = @($ok | Where-Object { $_ -like "$gwPrefix*" })
                    if ($same.Count -gt 0) { return $same[0] }
                }
                return $ok[0]
            }
        }
        if ($attempt -lt $maxAttempts) { Start-Sleep -Seconds $retryDelaySec }
    }
    return $null
}

Write-Log "开始运行（多设备）"

if (-not (Test-Path $DevicesPath)) {
    Write-Log "找不到设备列表：$DevicesPath"
    exit 1
}

try {
    $devices = @(Import-Csv -Path $DevicesPath -Delimiter "`t" -Encoding UTF8)
} catch {
    Write-Log "读取设备列表失败：$($_.Exception.Message)"
    exit 1
}

try {
    $lines = [System.IO.File]::ReadAllLines($HostsPath)
} catch {
    Write-Log "读不了 hosts（需要管理员权限）：$($_.Exception.Message)"
    exit 1
}
if (-not $lines -or $lines.Count -eq 0) {
    Write-Log "hosts 是空的，为防误伤不写"
    exit 1
}
$oldCount = $lines.Count
$changed  = $false
$seen     = @{}

foreach ($d in $devices) {
    if ($d.enabled -ne '1' -and $d.enabled -ne 'True' -and $d.enabled -ne 'true') { continue }

    $fqdn = $d.hostname
    $short = $d.name
    if ([string]::IsNullOrWhiteSpace($fqdn)) {
        if ([string]::IsNullOrWhiteSpace($short)) { continue }
        $fqdn = ($short.ToLower() + '.local')
    }

    # 跨设备去重：同一个名字只认第一台，避免解析到错误设备
    $fqdnKey = $fqdn.ToLowerInvariant()
    if ($seen.ContainsKey($fqdnKey)) {
        Write-Log "名称冲突：$fqdn 已被其他设备使用，跳过 $($d.name)"
        $d.lastResult = "名称冲突"
        continue
    }
    $seen[$fqdnKey] = $true

    $aliases = @()
    if ($d.extra) {
        foreach ($a in ($d.extra -split '[,;\s]+')) {
            if ([string]::IsNullOrWhiteSpace($a)) { continue }
            $ka = $a.ToLowerInvariant()
            if ($ka -eq $fqdnKey) { continue }
            if ($seen.ContainsKey($ka)) {
                Write-Log "别名冲突：$a 已被其他设备使用，已跳过"
                continue
            }
            $seen[$ka] = $true
            $aliases += $a
        }
    }

    $ip = Resolve-TargetIp $fqdn $short
    if (-not $ip) {
        Write-Log "解析失败：$($d.name) / $fqdn"
        $d.lastResult = "解析失败"
        continue
    }

    $escapedFqdn = [regex]::Escape($fqdn)
    $found = $false
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^\s*#') { continue }
        if ($lines[$i] -notmatch "(^|\s)$escapedFqdn(\s|$)") { continue }

        $oldLine = $lines[$i]
        if ($oldLine -match '^(\s*)(\S+)(\s+.*)$') {
            $suffix = $Matches[3]
            foreach ($a in $aliases) {
                $ea = [regex]::Escape($a)
                if ($suffix -notmatch "(^|\s)$ea(\s|$)") { $suffix += " $a" }
            }
            $newLine = $Matches[1] + $ip + $suffix
        } else {
            $newLine = "$ip $fqdn"
            if ($aliases.Count -gt 0) { $newLine += " " + ($aliases -join ' ') }
        }
        if ($oldLine -ne $newLine) {
            $lines[$i] = $newLine
            $changed = $true
        }
        $found = $true
        break
    }

    if (-not $found) {
        $newLine = "$ip $fqdn"
        if ($aliases.Count -gt 0) { $newLine += " " + ($aliases -join ' ') }
        $lines += $marker
        $lines += $newLine
        $changed = $true
        Write-Log "追加 hosts：$newLine"
    }

    $d.lastIp = $ip
    $d.lastResult = "ok"
    Write-Log "更新 $($d.name)：$fqdn -> $ip"
}

try {
    $devices | Export-Csv -Path $DevicesPath -Delimiter "`t" -NoTypeInformation -Encoding UTF8
} catch {
    Write-Log "写回设备列表失败：$($_.Exception.Message)"
}

if (-not $changed) {
    Write-Log "hosts 无变化"
    exit 0
}

if ($lines.Count -lt $oldCount) {
    Write-Log "行数异常（$oldCount -> $($lines.Count)），放弃写入"
    exit 1
}

$tmpPath = "$HostsPath.new"
try {
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllLines($tmpPath, $lines, $utf8NoBom)
    [System.IO.File]::Replace($tmpPath, $HostsPath, [NullString]::Value)
    Write-Log "hosts 已更新"
} catch {
    try {
        Move-Item -LiteralPath $tmpPath -Destination $HostsPath -Force -ErrorAction Stop
        Write-Log "hosts 已更新（Move）"
    } catch {
        Write-Log "写 hosts 失败：$($_.Exception.Message)"
        Remove-Item -LiteralPath $tmpPath -Force -ErrorAction SilentlyContinue
        exit 1
    }
}
Remove-Item -LiteralPath $tmpPath -Force -ErrorAction SilentlyContinue
