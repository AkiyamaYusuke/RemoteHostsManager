# 关闭旧实例 -> 选择 dist 下最新的 light 版本 -> 安装为固定名 -> 启动（自动提权）
$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
    ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process -FilePath 'powershell.exe' -Verb RunAs `
        -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}

$proj = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$dist = Join-Path $proj 'dist'
$src = Get-ChildItem -Path $dist -Filter 'RemoteHostsManager-light-v*.exe' -File -ErrorAction SilentlyContinue |
       Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $src) { throw "找不到新版本：$dist\RemoteHostsManager-light-v*.exe" }

$srcPath = $src.FullName
$dst = Join-Path $env:USERPROFILE 'RemoteHostsManager.exe'

Get-Process -Name 'RemoteHostsManager*' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

# 等进程退出 + 文件锁释放（杀软/内核可能延迟释放）
$deadline = (Get-Date).AddSeconds(15)
while ((Get-Date) -lt $deadline) {
    $running = @(Get-Process -Name 'RemoteHostsManager*' -ErrorAction SilentlyContinue).Count
    $locked = $false
    foreach ($p in @($srcPath, $dst)) {
        if (-not (Test-Path $p)) { continue }
        try {
            $fs = [System.IO.File]::Open($p, 'Open', 'ReadWrite', 'None')
            $fs.Close()
        } catch { $locked = $true }
    }
    if ($running -eq 0 -and -not $locked) { break }
    Start-Sleep -Milliseconds 500
}

Copy-Item $srcPath $dst -Force

Write-Output "已更新：$dst（来源：$($src.Name)）"
Start-Process -FilePath $dst
Start-Sleep -Milliseconds 800
exit
