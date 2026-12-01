param(
    [Parameter(Mandatory = $true)][string]$Alias,
    [string]$HostName = "",
    [string]$User = "",
    [string]$ConfigPath = (Join-Path $env:USERPROFILE '.ssh\config'),
    [switch]$Remove
)

# 在 ~/.ssh/config 里维护一个受管块：
#   # >>> RemoteHostsManager: <alias>
#   Host <alias>
#       HostName <hostname>
#       User <user>
#   # <<< RemoteHostsManager: <alias>
#
# -Remove 只删除该别名的受管块，不添加。

$ErrorActionPreference = 'Stop'

$dir = Split-Path -Parent $ConfigPath
if ($dir -and -not (Test-Path -LiteralPath $dir)) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
}

$start = "# >>> RemoteHostsManager: $Alias"
$end   = "# <<< RemoteHostsManager: $Alias"

$lines = @()
if (Test-Path -LiteralPath $ConfigPath) {
    $lines = @(Get-Content -LiteralPath $ConfigPath -Encoding UTF8)
}

$out = @()
$skip = $false
foreach ($l in $lines) {
    if ($l -eq $start) { $skip = $true; continue }
    if ($l -eq $end)   { $skip = $false; continue }
    if (-not $skip)    { $out += $l }
}

if (-not $Remove) {
    if ([string]::IsNullOrWhiteSpace($HostName)) {
        Write-Output "HOSTNAME_REQUIRED"
        exit 2
    }

    $block = @($start, "Host $Alias", "    HostName $HostName")
    if (-not [string]::IsNullOrWhiteSpace($User)) { $block += "    User $User" }
    $block += $end

    # 受管块放到文件最前面：OpenSSH 对同名 Host 以先出现的为准，
    # 这样即使以前手写过同一个别名，也会被受管块覆盖。
    $out = @($block) + @("") + $out
}

[System.IO.File]::WriteAllLines($ConfigPath, $out, (New-Object System.Text.UTF8Encoding($false)))

if ($Remove) {
    Write-Output "REMOVED=$Alias"
} else {
    Write-Output "OK=$Alias"
}
