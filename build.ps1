param(
    # ================== 参数说明（按位置传递） ==================
    # 参数 1（Position 0）: 版本类型，可选 light | full | all，默认 light
    # 参数 2（Position 1）: 构建配置，可选 release | debug，默认 release
    #
    # 用法示例：
    #   build.ps1                     -> light + release
    #   build.ps1 light               -> 轻量版 + release
    #   build.ps1 full                -> 完整版 + release
    #   build.ps1 all                 -> 两个版本都编
    #   build.ps1 light debug         -> 轻量版 + 调试构建
    #
    # cmd 里通过 build.cmd 调用（.ps1 没有文件关联）：
    #   build.cmd light
    #   build.cmd light debug
    # ==========================================================
    [Parameter(Position = 0)]
    [ValidateSet('light', 'full', 'all')]
    [string]$Version = 'light',

    [Parameter(Position = 1)]
    [ValidateSet('release', 'debug')]
    [string]$Configuration = 'release'
)

# ============================================================
# Remote Hosts Manager 构建脚本
#
# 位置参数：
#   第 1 个：版本类型  light（默认）| full | all
#   第 2 个：构建配置  release（默认）| debug
#
# 用法：
#   build.ps1                     -> light + release
#   build.ps1 light               -> 轻量版 + release
#   build.ps1 full                -> 完整版 + release
#   build.ps1 all                 -> 两个版本都编
#   build.ps1 light debug         -> 轻量版 + 调试构建
#
# 在 cmd 中：build.cmd light / build.cmd light debug / build.cmd all
#
# 输出：
#   light\dist\RemoteHostsManager.exe
#   full\dist\RemoteHostsManager.exe   （实现后）
# ============================================================

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$mode = $Configuration.ToLowerInvariant()

# 读取 version.ini，生成 v<version>-<date>-<sequence>
function Get-BuildVersion {
    $cfgPath = Join-Path $root 'version.ini'
    $semver = '1.0.0'
    $dateCfg = ''
    $seqCfg = ''

    if (Test-Path $cfgPath) {
        foreach ($line in Get-Content $cfgPath) {
            if ($line -match '^\s*#' -or $line -notmatch '=') { continue }
            $parts = $line -split '=', 2
            $k = $parts[0].Trim().ToLowerInvariant()
            $v = $parts[1].Trim()
            switch ($k) {
                'version'  { $semver = $v }
                'date'     { $dateCfg = $v }
                'sequence' { $seqCfg = $v }
            }
        }
    }

    if (-not $semver) { $semver = '1.0.0' }
    if ($dateCfg) { $date = $dateCfg } else { $date = Get-Date -Format 'yyyyMMdd' }

    if ($seqCfg) {
        # 手动指定序号
        if ($seqCfg -match '^\d+$') { $seq = '{0:D2}' -f [int]$seqCfg } else { $seq = $seqCfg }
    }
    else {
        # 留空：取 Git 提交数（至少 1），可复现且不产生额外文件
        $seqNum = 1
        try {
            $git = Get-Command git -ErrorAction SilentlyContinue
            if ($git) {
                $raw = & $git.Source rev-list --count HEAD 2>$null
                if ($raw -match '^\d+$') {
                    $seqNum = [int]$raw
                    if ($seqNum -lt 1) { $seqNum = 1 }
                }
            }
        } catch { }
        $seq = '{0:D2}' -f $seqNum
    }

    return [pscustomobject]@{
        SemVer = $semver
        Date   = $date
        Seq    = $seq
        Full   = "v$semver-$date-$seq"
    }
}

$buildVersion = Get-BuildVersion

# 动态定位 .NET Framework 自带的 csc，不写死盘符
$fwDir = [System.Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$csc = Join-Path $fwDir 'csc.exe'
if (-not (Test-Path $csc)) {
    $fwDir = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
    $csc = Join-Path $fwDir 'csc.exe'
}
if (-not (Test-Path $csc)) { throw "找不到 csc.exe（.NET Framework 可能未安装）" }
$winforms = Join-Path $fwDir 'System.Windows.Forms.dll'
$drawing  = Join-Path $fwDir 'System.Drawing.dll'
foreach ($dll in @($winforms, $drawing)) {
    if (-not (Test-Path $dll)) { throw "找不到程序集：$dll" }
}

function Build-One([string]$name) {
    $proj   = Join-Path $root $name
    $src    = Join-Path $proj 'src'
    $dist   = Join-Path $proj 'dist'
    $assets = Join-Path $proj 'assets'
    $cs     = Join-Path $src 'Launcher.cs'

    if (-not (Test-Path $cs)) {
        Write-Output "[$name] 尚未实现（缺少 $cs），跳过。"
        return
    }

    New-Item -ItemType Directory -Force -Path $dist | Out-Null

    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $proj 'tools\make-icon.ps1')
    if ($LASTEXITCODE -ne 0) { throw "[$name] 图标生成失败" }
    $ico = Join-Path $assets 'app.ico'
    if (-not (Test-Path $ico)) { throw "[$name] 找不到图标：$ico" }

    # csc 按 ANSI 读源码；先转 UTF-8 BOM
    $text = [System.IO.File]::ReadAllText($cs, (New-Object System.Text.UTF8Encoding($false)))
    [System.IO.File]::WriteAllText($cs, $text, (New-Object System.Text.UTF8Encoding($true)))

    $out = Join-Path $dist 'RemoteHostsManager.exe'

    # 生成版本信息（写入 exe 的文件/产品属性）
    $objDir = Join-Path $proj 'obj'
    New-Item -ItemType Directory -Force -Path $objDir | Out-Null
    $verCs = Join-Path $objDir 'VersionInfo.cs'

    $numeric = $buildVersion.SemVer
    if ($numeric -notmatch '^\d+\.\d+\.\d+$') { $numeric = '1.0.0' }
    $fileVer = "$numeric.0"

    $vi = @"
using System.Reflection;
[assembly: AssemblyVersion("$fileVer")]
[assembly: AssemblyFileVersion("$fileVer")]
[assembly: AssemblyInformationalVersion("$($buildVersion.Full)")]
[assembly: AssemblyProduct("Remote Hosts Manager")]
[assembly: AssemblyTitle("Remote Hosts Manager")]
[assembly: AssemblyDescription("局域网远程设备管理器")]
"@
    [System.IO.File]::WriteAllText($verCs, $vi, (New-Object System.Text.UTF8Encoding($true)))

    $cscArgs = @(
        '/nologo',
        '/target:winexe',
        '/platform:anycpu',
        "/out:$out",
        "/win32manifest:$(Join-Path $src 'app.manifest')",
        "/win32icon:$ico",
        "/r:$winforms",
        "/r:$drawing",
        "/resource:$(Join-Path $src 'update-hosts.ps1'),update-hosts.ps1",
        "/resource:$(Join-Path $src 'register-task.ps1'),register-task.ps1",
        "/resource:$(Join-Path $src 'status.ps1'),status.ps1",
        "/resource:$(Join-Path $src 'discover.ps1'),discover.ps1",
        "/resource:$(Join-Path $src 'ssh-alias.ps1'),ssh-alias.ps1",
        "/resource:$(Join-Path $src 'details.ps1'),details.ps1",
        "/resource:$ico,app.ico"
    )
    if ($mode -eq 'debug') {
        $cscArgs += '/debug+'
        $cscArgs += '/optimize-'
    } else {
        $cscArgs += '/optimize+'
    }
    $cscArgs += $cs
    $cscArgs += $verCs

    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) { throw "[$name] 编译失败（退出码 $LASTEXITCODE）" }

    # release 构建不需要调试符号，顺手清理 debug 遗留的 .pdb
    if ($mode -eq 'release') {
        Get-ChildItem -Path $dist -Filter '*.pdb' -ErrorAction SilentlyContinue |
            Remove-Item -Force -ErrorAction SilentlyContinue
    }

    # 额外产出带版本号的文件名，方便 GitHub Release / 打包分发
    $versioned = Join-Path $dist ("RemoteHostsManager-$($buildVersion.Full).exe")
    Copy-Item $out $versioned -Force

    Write-Output "[$name] 已生成（$mode）：$out"
    Write-Output "[$name] 版本：$($buildVersion.Full)"
    Write-Output "[$name] 版本副本：$versioned"
}

switch ($Version) {
    'light' { Build-One 'light' }
    'full'  { Build-One 'full' }
    'all'   { Build-One 'light'; Build-One 'full' }
}
