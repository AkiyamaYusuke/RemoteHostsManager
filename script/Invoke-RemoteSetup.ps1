<#
.SYNOPSIS
    在 Windows 上用一条命令把 Linux 主机配置成 RemoteHostsManager 可管理状态。

.DESCRIPTION
    1. 检查本机 OpenSSH 客户端；
    2. 没有 SSH 密钥时自动生成 ~/.ssh/id_ed25519；
    3. 把 setup-linux.sh 复制到目标主机；
    4. 通过 ssh -t 执行脚本（sudo 会在终端里提示输入密码）；
    5. 用 BatchMode 验证公钥登录，并打印 RHM 中应填写的设备信息。

    本脚本不写死任何用户名、主机名、IP；所有值都由参数或当前环境决定。

.PARAMETER TargetHost
    目标 Linux 主机：IP、短主机名或 <主机名>.local。

.PARAMETER TargetUser
    目标主机上的登录用户（脚本会为该用户授权公钥，并对其检查 SSH 条件）。

.PARAMETER TargetPort
    SSH 端口，默认 22。

.PARAMETER RhmName
    可选：把目标主机名改成这个值（一般与 RHM 中的「设备名称」一致）。
    不填则保持当前主机名。

.PARAMETER KeyPath
    可选：指定要授权的公钥文件（.pub）。默认自动查找 id_ed25519.pub / id_rsa.pub。

.PARAMETER ScriptPath
    可选：setup-linux.sh 的路径，默认与本脚本同目录。

.PARAMETER ExtraArgs
    可选：追加给 setup-linux.sh 的参数，例如 --enable-firewall、--ports 3389,445。

.PARAMETER CheckOnly
    只做体检：远程执行 setup-linux.sh --check，不修改目标机，也不需要 sudo。
    适合在正式配置前确认网络、SSH、密钥、mDNS 的现状。

.PARAMETER NoSudo
    目标用户就是 root、或系统没有 sudo 时使用：远程直接 bash setup-linux.sh。
    默认使用 sudo 执行（普通用户需要）。

.NOTES
    自举前提（三选一）：
      A. 目标机已授权本机公钥 —— 全程免密；
      B. 目标机仍允许密码登录 —— scp/ssh 会提示输入一次密码，ssh -t 再提示 sudo 密码；
      C. 密码登录已禁用且没有公钥 —— 远程无法自举，只能在控制台/IPMI 先跑一次
         setup-linux.sh，或临时允许密码登录。

.EXAMPLE
    .\Invoke-RemoteSetup.ps1 -TargetHost 192.168.1.50 -TargetUser alice

.EXAMPLE
    .\Invoke-RemoteSetup.ps1 -TargetHost ubuntu-dev.local -TargetUser alice -RhmName ubuntu-dev -ExtraArgs '--enable-firewall','--disable-password'
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$TargetHost,

    [Parameter(Mandatory = $true)]
    [string]$TargetUser,

    [int]$TargetPort = 22,

    [string]$RhmName,

    [string]$KeyPath,

    [string]$ScriptPath,

    [string[]]$ExtraArgs = @(),

    [switch]$CheckOnly,

    [switch]$NoSudo
)

$ErrorActionPreference = 'Stop'

function Write-Step([string]$Message) { Write-Host "[rhm] $Message" -ForegroundColor Cyan }
function Write-Ok([string]$Message)   { Write-Host "[ OK ] $Message" -ForegroundColor Green }
function Write-Warn([string]$Message) { Write-Host "[WARN] $Message" -ForegroundColor Yellow }

# 把任意字符串安全地变成 POSIX shell 的单引号字面量
function ConvertTo-ShQuote([string]$Value) {
    return "'" + $Value.Replace("'", "'\''") + "'"
}

# ---------- 本机依赖 ----------
foreach ($tool in @('ssh', 'scp')) {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
        throw "找不到 $tool。请先安装 Windows OpenSSH 客户端（设置 → 应用 → 可选功能 → OpenSSH 客户端）。"
    }
}

# $PSScriptRoot 在 param 默认值里可能还是空的（PowerShell 5.1），所以放到函数体里解析
if (-not $ScriptPath) {
    $ScriptPath = Join-Path $PSScriptRoot 'setup-linux.sh'
}

if (-not (Test-Path -LiteralPath $ScriptPath)) {
    throw "找不到配置脚本：$ScriptPath"
}

# ---------- 找到或生成公钥 ----------
if (-not $KeyPath) {
    foreach ($candidate in @('id_ed25519.pub', 'id_rsa.pub')) {
        $p = Join-Path $env:USERPROFILE ".ssh\$candidate"
        if (Test-Path -LiteralPath $p) { $KeyPath = $p; break }
    }
}

if (-not $KeyPath) {
    if (-not (Get-Command ssh-keygen -ErrorAction SilentlyContinue)) {
        throw "没有找到 SSH 公钥，也没有 ssh-keygen。请先运行 ssh-keygen -t ed25519。"
    }
    $keyDir = Join-Path $env:USERPROFILE '.ssh'
    if (-not (Test-Path -LiteralPath $keyDir)) {
        New-Item -ItemType Directory -Path $keyDir -Force | Out-Null
    }
    $privateKey = Join-Path $keyDir 'id_ed25519'
    Write-Step "未找到 SSH 公钥，生成 $privateKey（空口令）"
    & ssh-keygen -t ed25519 -N '""' -C "$env:USERNAME@$env:COMPUTERNAME" -f $privateKey
    if ($LASTEXITCODE -ne 0) { throw "ssh-keygen 执行失败（退出码 $LASTEXITCODE）" }
    $KeyPath = "$privateKey.pub"
}

if (-not (Test-Path -LiteralPath $KeyPath)) {
    throw "公钥文件不存在：$KeyPath"
}

$pubKeys = @(
    Get-Content -LiteralPath $KeyPath |
        ForEach-Object { $_.Trim() -replace "`r", "" } |
        Where-Object { $_ -ne '' -and -not $_.StartsWith('#') }
)
if ($pubKeys.Count -eq 0) { throw "公钥文件里没有有效内容：$KeyPath" }

foreach ($key in $pubKeys) {
    if ($key -notmatch '^(ssh-|ecdsa-sha2-|sk-)') {
        throw "公钥格式不正确（应以 ssh- / ecdsa-sha2- / sk- 开头）：$($key.Substring(0, [Math]::Min(40, $key.Length)))..."
    }
}

Write-Step "使用公钥：$KeyPath（$($pubKeys.Count) 个）"

# ---------- 自举通道检测 ----------
# 这一步也顺便把目标机 host key 收进 known_hosts，避免后面 scp/ssh 再问。
Write-Step "检查目标机是否已授权本机公钥"
& ssh -o BatchMode=yes -o NumberOfPasswordPrompts=0 -o ConnectTimeout=8 `
       -o StrictHostKeyChecking=accept-new -p $TargetPort `
       "${TargetUser}@${TargetHost}" 'true' 2>$null | Out-Null
$keyAuthOk = ($LASTEXITCODE -eq 0)

if ($keyAuthOk) {
    Write-Step "公钥已授权，本次操作可全程免密"
} else {
    Write-Warn "目标机尚未授权本机公钥。"
    Write-Warn "接下来的 scp/ssh 会提示输入 SSH 密码；ssh -t 还会提示 sudo 密码。"
    Write-Warn "如果目标机已禁用密码登录（PasswordAuthentication no），远程无法自举："
    Write-Warn "  请先在目标机控制台/IPMI 运行 setup-linux.sh，或临时允许密码登录。"
}

# ---------- 复制脚本 ----------
$remoteTmp = "/tmp/setup-linux-$(Get-Date -Format 'yyyyMMddHHmmss').sh"
Write-Step "复制 setup-linux.sh 到 ${TargetHost}:$remoteTmp"
& scp -P $TargetPort -o ConnectTimeout=10 -o StrictHostKeyChecking=accept-new `
     $ScriptPath "${TargetUser}@${TargetHost}:$remoteTmp"
if ($LASTEXITCODE -ne 0) {
    throw ("scp 失败（退出码 $LASTEXITCODE）。常见原因：`n" +
           "  1. 地址/端口/用户名不对，或网络不通；`n" +
           "  2. 目标机没有本机公钥，且已禁用密码登录 —— 远程无法自举；`n" +
           "  3. 目标机 host key 变了（重装系统）—— 先删除 known_hosts 里的旧记录。`n" +
           "请先在能登录目标机的终端里确认，或参考 script/README.md 的「自举前提」。")
}

# ---------- 远程执行 ----------
$remoteArgs = @()
if (-not $CheckOnly -and -not $NoSudo) { $remoteArgs += 'sudo' }
$remoteArgs += @('bash', $remoteTmp, '--user', $TargetUser)

if ($CheckOnly) {
    $remoteArgs += '--check'
} else {
    foreach ($key in $pubKeys) { $remoteArgs += @('--key', $key) }
    if ($RhmName) { $remoteArgs += @('--hostname', $RhmName) }
}
if ($ExtraArgs.Count -gt 0) { $remoteArgs += $ExtraArgs }

$remoteCommand = ($remoteArgs | ForEach-Object { ConvertTo-ShQuote $_ }) -join ' '

if ($CheckOnly) {
    Write-Step "在目标主机上执行体检（不需要 sudo）"
    & ssh -t -p $TargetPort -o ConnectTimeout=10 -o StrictHostKeyChecking=accept-new -o LogLevel=ERROR `
           "${TargetUser}@${TargetHost}" $remoteCommand
} else {
    Write-Step "在目标主机上执行配置（sudo 可能要求输入密码）"
    & ssh -t -p $TargetPort -o ConnectTimeout=10 -o StrictHostKeyChecking=accept-new -o LogLevel=ERROR `
           "${TargetUser}@${TargetHost}" $remoteCommand
}
$setupExit = $LASTEXITCODE

# ---------- 验证 ----------
$verifyOutput = @()
$verifyExit = 1
$remoteHostname = ''

Write-Step "验证公钥登录（BatchMode，不提示密码）"
try {
    $verifyOutput = @(
        & ssh -o BatchMode=yes -o NumberOfPasswordPrompts=0 -o ConnectTimeout=10 `
              -o StrictHostKeyChecking=accept-new -p $TargetPort `
              "${TargetUser}@${TargetHost}" 'echo RHM_OK; hostname' 2>$null
    )
    $verifyExit = $LASTEXITCODE
} catch {
    $verifyExit = 1
}

if ($verifyExit -eq 0 -and ($verifyOutput -join "`n") -match 'RHM_OK') {
    $index = [Array]::IndexOf($verifyOutput, 'RHM_OK')
    if ($index -ge 0 -and $index + 1 -lt $verifyOutput.Count) {
        $remoteHostname = ([string]$verifyOutput[$index + 1]).Trim()
    }
    Write-Ok "公钥登录成功"
} else {
    Write-Warn "公钥登录验证未通过（退出码 $verifyExit）。配置可能已完成，但还需要检查公钥/sshd/防火墙。"
}

if (-not $remoteHostname) { $remoteHostname = $RhmName }
if (-not $remoteHostname) { $remoteHostname = $TargetHost }

# ---------- 给 RHM 的使用说明 ----------
Write-Host ''
Write-Host '在 RemoteHostsManager 中这样填写：' -ForegroundColor Cyan
Write-Host "    设备名称 / 主机名 : $remoteHostname"
Write-Host "    hosts 别名        : 可选（如 dev）"
Write-Host "    IP                : 可留空，交给 mDNS/hosts 自动更新"
Write-Host "    SSH 用户          : $TargetUser"
Write-Host ''
Write-Host 'Windows 端手动验证（PowerShell）：' -ForegroundColor Cyan
Write-Host "    ssh -o BatchMode=yes -o NumberOfPasswordPrompts=0 $TargetUser@$remoteHostname.local `"echo RHM_OK`""
Write-Host ''

if ($CheckOnly) {
    if ($setupExit -eq 0) {
        Write-Ok "体检通过"
    } else {
        Write-Warn "体检发现未满足项（退出码 $setupExit），详见上方输出"
    }
    exit $setupExit
}

if ($setupExit -ne 0) {
    throw "目标主机的 setup-linux.sh 以退出码 $setupExit 结束；请根据上面的输出修复后重跑。"
}
