# 关闭旧实例 -> 覆盖 C 盘 exe -> 启动新版（自动提权）
$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process -FilePath 'powershell.exe' -Verb RunAs `
        -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}
$src = Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) 'dist\RemoteHostsManager.exe'
$dst = Join-Path $env:USERPROFILE 'RemoteHostsManager.exe'

if (-not (Test-Path $src)) { throw "找不到新版本：$src" }

Get-Process -Name 'RemoteHostsManager' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

# 等进程退出 + 源/目标文件锁释放（杀软/内核可能延迟释放）
$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline) {
    $running = @(Get-Process -Name 'RemoteHostsManager' -ErrorAction SilentlyContinue).Count
    $locked = $false
    foreach ($p in @($src, $dst)) {
        if (-not (Test-Path $p)) { continue }
        try {
            $fs = [System.IO.File]::Open($p, 'Open', 'ReadWrite', 'None')
            $fs.Close()
        } catch { $locked = $true }
    }
    if ($running -eq 0 -and -not $locked) { break }
    Start-Sleep -Milliseconds 500
}

Copy-Item $src $dst -Force

Write-Output "已更新：$dst"
Start-Process -FilePath $dst
Start-Sleep -Milliseconds 800
exit
