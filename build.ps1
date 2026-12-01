param(
    # ================== 参数说明（按位置传递） ==================
    # 参数 1（Position 0）: 版本类型，可选 light | full | all，默认 full
    # 参数 2（Position 1）: 构建配置，可选 release | debug，默认 release
    #
    # light：与 full 同一套 WPF 代码，便携运行（不弹安装器）
    # full ：同一套代码，双击进入安装/更新界面
    #
    # 用法示例：
    #   build.ps1                     -> full + release
    #   build.ps1 light               -> 便携版 + release
    #   build.ps1 full                -> 安装版 + release
    #   build.ps1 all                 -> 两个都编
    #   build.ps1 light debug         -> 便携版 + 调试构建
    # ==========================================================
    [Parameter(Position = 0)]
    [ValidateSet('light', 'full', 'all')]
    [string]$Version = 'full',

    [Parameter(Position = 1)]
    [ValidateSet('release', 'debug')]
    [string]$Configuration = 'release'
)

# ============================================================
# Remote Hosts Manager 构建脚本（根目录唯一的 RemoteHostsManager.csproj）
#
# 输出（按版本分目录，dist\v<version>\）：
#   dist\v<version>\RemoteHostsManager-v<完整版本>.exe           安装版（默认）
#   dist\v<version>\RemoteHostsManager-portable-v<完整版本>.exe  便携版（light 参数）
#
# 依赖：.NET SDK（dotnet build）或 Visual Studio 的 MSBuild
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
        if ($seqCfg -match '^\d+$') { $seq = '{0:D2}' -f [int]$seqCfg } else { $seq = $seqCfg }
    }
    else {
        # 每个版本独立计数：扫描 dist\v<version> 里已有的产物，新版本从 01 开始
        $seqNum = 1
        try {
            $versionDir = Join-Path (Join-Path $root 'dist') ('v' + $semver)
            if (Test-Path -LiteralPath $versionDir) {
                $max = 0
                Get-ChildItem -LiteralPath $versionDir -Filter '*.exe' -File -ErrorAction SilentlyContinue |
                    ForEach-Object {
                        if ($_.Name -match '-(\d{8})-(\d{2,})\.exe$') {
                            $n = [int]$matches[2]
                            if ($n -gt $max) { $max = $n }
                        }
                    }
                $seqNum = $max + 1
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

# 把编译产物移动到 dist 下的带版本号文件名；同名覆盖，失败重试
function Move-Artifact([string]$source, [string]$target) {
    for ($i = 0; $i -lt 5; $i++) {
        try {
            Move-Item -LiteralPath $source -Destination $target -Force -ErrorAction Stop
            return $true
        } catch {
            try {
                Copy-Item -LiteralPath $source -Destination $target -Force -ErrorAction Stop
                Remove-Item -LiteralPath $source -Force -ErrorAction SilentlyContinue
                return $true
            } catch {
                Start-Sleep -Milliseconds 800
            }
        }
    }
    return $false
}

function Build-App([string]$flavor) {
    $projDir = $root
    $csproj  = Join-Path $projDir 'RemoteHostsManager.csproj'
    $dist    = Join-Path $root 'dist'
    if (-not (Test-Path $csproj)) { throw "[$flavor] 找不到项目文件：$csproj" }

    New-Item -ItemType Directory -Force -Path $dist | Out-Null

    # 清理旧固定名/旧版命名；保留 logs 和新命名的历史版本
    foreach ($pat in @('RemoteHostsManager.exe', 'RemoteHostsManager.exe.config',
                       'RemoteHostsManager-full-v*.exe', 'RemoteHostsManager-light-v*.exe')) {
        Get-ChildItem -Path $dist -Filter $pat -ErrorAction SilentlyContinue |
            Remove-Item -Force -ErrorAction SilentlyContinue
    }

    # 按语义版本分目录：dist\v<version>\（如 dist\v1.0.0\）
    $outDir = Join-Path $dist ('v' + $buildVersion.SemVer)
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $projDir 'tools\make-icon.ps1')
    if ($LASTEXITCODE -ne 0) { throw "[$flavor] 图标生成失败" }

    $numeric = $buildVersion.SemVer
    if ($numeric -notmatch '^\d+\.\d+\.\d+$') { $numeric = '1.0.0' }
    $fileVer = "$numeric.0"

    if ($flavor -eq 'light') {
        $config = if ($mode -eq 'debug') { 'LightDebug' } else { 'Light' }
    }
    else {
        $config = if ($mode -eq 'debug') { 'Debug' } else { 'Release' }
    }

    $stage = Join-Path $projDir ("obj\stage-" + $flavor)
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null

    $props = @(
        "-p:Version=$($buildVersion.SemVer)",
        "-p:AssemblyVersion=$fileVer",
        "-p:FileVersion=$fileVer",
        "-p:InformationalVersion=$($buildVersion.Full)",
        "-p:OutputPath=$stage\"
    )

    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($dotnet) {
        & $dotnet.Source build $csproj -c $config --nologo -v:minimal @props
        if ($LASTEXITCODE -ne 0) { throw "[$flavor] 编译失败（退出码 $LASTEXITCODE）" }
    }
    else {
        $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
        $msbuild = $null
        if (Test-Path $vswhere) {
            $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' 2>$null | Select-Object -First 1
        }
        if (-not $msbuild -or -not (Test-Path $msbuild)) {
            throw "[$flavor] 找不到 dotnet 或 MSBuild，请安装 .NET SDK（https://dotnet.microsoft.com/download）"
        }
        & $msbuild $csproj /t:Rebuild "/p:Configuration=$config" /nologo /v:m @props
        if ($LASTEXITCODE -ne 0) { throw "[$flavor] 编译失败（退出码 $LASTEXITCODE）" }
    }

    $out = Join-Path $stage 'RemoteHostsManager.exe'
    if (-not (Test-Path $out)) { throw "[$flavor] 编译完成但找不到输出：$out" }

    $fileName = if ($flavor -eq 'light') {
        "RemoteHostsManager-portable-$($buildVersion.Full).exe"
    } else {
        "RemoteHostsManager-$($buildVersion.Full).exe"
    }
    $versioned = Join-Path $outDir $fileName
    $moved = Move-Artifact $out $versioned
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue }

    if ($mode -eq 'release') {
        Get-ChildItem -Path $dist -Filter '*.pdb' -ErrorAction SilentlyContinue |
            Remove-Item -Force -ErrorAction SilentlyContinue
    }

    if (-not $moved) { throw "[$flavor] 无法写入产物（可能正在运行）：$versioned" }

    Write-Output "[$flavor] 已生成（$mode）：$versioned"
    Write-Output "[$flavor] 版本：$($buildVersion.Full)"
}

switch ($Version) {
    'light' { Build-App 'light' }
    'full'  { Build-App 'full' }
    'all'   { Build-App 'light'; Build-App 'full' }
}
