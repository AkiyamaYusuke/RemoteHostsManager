# 管理员运行：关闭旧实例 -> 重新编译 -> 覆盖 C 盘 exe -> 启动
$ErrorActionPreference = 'Stop'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Split-Path -Parent $here          # light
$repo = Split-Path -Parent $proj          # 仓库根（build.ps1 在这里）
$exe  = Join-Path $proj 'dist\RemoteHostsManager.exe'
$dst  = Join-Path $env:USERPROFILE 'RemoteHostsManager.exe'

try {
    Get-Process -Name 'RemoteHostsManager' -ErrorAction SilentlyContinue |
        Stop-Process -Force -ErrorAction SilentlyContinue

    # 等进程完全退出、文件句柄释放（杀软/内核可能延迟释放）
    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        $running = @(Get-Process -Name 'RemoteHostsManager' -ErrorAction SilentlyContinue).Count
        $locked = $false
        if (Test-Path $exe) {
            try {
                $fs = [System.IO.File]::Open($exe, 'Open', 'ReadWrite', 'None')
                $fs.Close()
            } catch { $locked = $true }
        }
        if ($running -eq 0 -and -not $locked) { break }
        Start-Sleep -Milliseconds 500
    }

    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'build.ps1') -Version light -Configuration release
    if ($LASTEXITCODE -ne 0) { throw "构建失败（退出码 $LASTEXITCODE）" }

    Copy-Item $exe $dst -Force
    Write-Host "已更新：$dst"
    Start-Process -FilePath $dst
    Start-Sleep -Milliseconds 600
    exit 0
}
catch {
    Write-Host "失败：$($_.Exception.Message)"
    Read-Host '按回车关闭'
    exit 1
}
