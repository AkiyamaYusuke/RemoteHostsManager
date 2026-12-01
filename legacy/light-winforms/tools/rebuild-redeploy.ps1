# 管理员运行：关闭旧实例 -> 重新编译 -> 安装最新 light 版本为固定名 -> 启动
$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Split-Path -Parent $here          # light
$repo = Split-Path -Parent $proj          # 仓库根（build.ps1 在这里）
$dist = Join-Path $proj 'dist'
$dst  = Join-Path $env:USERPROFILE 'RemoteHostsManager.exe'

try {
    Get-Process -Name 'RemoteHostsManager*' -ErrorAction SilentlyContinue |
        Stop-Process -Force -ErrorAction SilentlyContinue

    # 等进程完全退出、部署目标文件句柄释放
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        $running = @(Get-Process -Name 'RemoteHostsManager*' -ErrorAction SilentlyContinue).Count
        $locked = $false
        if (Test-Path $dst) {
            try {
                $fs = [System.IO.File]::Open($dst, 'Open', 'ReadWrite', 'None')
                $fs.Close()
            } catch { $locked = $true }
        }
        if ($running -eq 0 -and -not $locked) { break }
        Start-Sleep -Milliseconds 500
    }

    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'build.ps1') -Version light -Configuration release
    if ($LASTEXITCODE -ne 0) { throw "构建失败（退出码 $LASTEXITCODE）" }

    $src = Get-ChildItem -Path $dist -Filter 'RemoteHostsManager-light-v*.exe' -File -ErrorAction SilentlyContinue |
           Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $src) { throw "找不到新版本：$dist\RemoteHostsManager-light-v*.exe" }

    Copy-Item $src.FullName $dst -Force
    Write-Host "已更新：$dst（来源：$($src.Name)）"
    Start-Process -FilePath $dst
    Start-Sleep -Milliseconds 600
    exit 0
}
catch {
    Write-Host "失败：$($_.Exception.Message)"
    Read-Host '按回车关闭'
    exit 1
}
