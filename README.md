# Remote Hosts Manager

局域网远程设备管理器：自动发现设备、维护 hosts、管理 SSH 别名与计划任务。

- 不绑定任何特定设备/用户名/主机名，换机器只需在界面里扫描或编辑；
- 单文件 exe（内置全部 PowerShell 脚本与图标），双击即弹 UAC；
- 支持设备多选，勾选哪些设备就更新哪些设备；
- 每台设备可自定义显示名称、主机名/FQDN、Host 名称（SSH）、SSH 用户、hosts 别名；
- 设备详情：MAC、开放服务、延迟、系统版本（OS/KERNEL）、SSH banner、公钥指纹、RDP 证书、SSH 密钥状态；
- 点「SSH 连接」写入 `~/.ssh/config` 受管块，并用 `cmd /k ssh <名称>` 直接进入远程 shell。

## 版本与目录结构

两个版本共用同一套构建入口：

| 版本 | 说明 | 产物 |
|---|---|---|
| `light` | 轻量版：C# 壳 + 内嵌 PowerShell 脚本，零第三方依赖 | `light\dist\RemoteHostsManager.exe` |
| `full` | 完整版：原生实现、不依赖 PowerShell（规划中） | `full\dist\RemoteHostsManager.exe` |

```
RemoteHostsManager/
├─ build.cmd                    ← build.cmd light | full | all
├─ build.ps1
├─ README.md
├─ light/                       ← 轻量版（当前实现）
│  ├─ src/                      ← Launcher.cs、app.manifest、各 .ps1
│  ├─ tools/                    ← make-icon.ps1、deploy.ps1/.cmd、rebuild-redeploy.ps1
│  ├─ assets/                   ← app.ico（构建时自动生成）
│  └─ dist/                     ← 构建产物
├─ full/                        ← 完整版骨架（占位）
│  ├─ src/  tools/  assets/  dist/
└─ shared/                      ← 两版共用资源（占位）
```

> 旧版脚本未纳入本仓库，构建只需要 `light/`（以及后续的 `full/`、`shared/`）。

## 构建

```bat
cd /d <项目根目录>
build.cmd                :: light + release
build.cmd light          :: 轻量版
build.cmd full           :: 完整版（实现后）
build.cmd all            :: 两个都编
build.cmd light debug    :: 调试构建
```

PowerShell 里可以直接传位置参数：

```powershell
.\build.ps1 light
.\build.ps1 light debug
```

cmd 里不能直接跑 `.ps1`（没有文件关联），用 `build.cmd`，或：

```bat
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 light
```

- 双击 `build.cmd` 默认编轻量版；窗口会在结束时停住方便看结果。
- 产物：`light\dist\RemoteHostsManager.exe`、`full\dist\RemoteHostsManager.exe`
- 依赖：Windows 自带的 .NET Framework（csc）与 PowerShell 5.1，无需安装 SDK。

## 部署

```bat
light\tools\deploy.cmd
```

自动提权：关闭旧实例 → 覆盖 `%USERPROFILE%\RemoteHostsManager.exe` → 启动新版。

如果 dist 被运行中的实例占用，用一键脚本（关闭 → 重编译 → 覆盖 → 启动）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File light\tools\rebuild-redeploy.ps1
```

## 使用

1. **扫描设备**：探测局域网（ARP + 22/445/3389 端口 + NetBIOS/反向 DNS/mDNS），
   找到的设备默认**不勾选**，勾选后参与更新；扫描会带上 MAC 和服务。
2. **编辑设备**：右键 →「编辑设备…」，可改显示名称、主机名/FQDN、Host 名称（SSH）、SSH 用户、
   hosts 别名（逗号或空格分隔，不能混用）、启用状态。列表里也可直接双击编辑。
3. **设备详情**：右键 →「设备详情…」，可刷新并查看 MAC、服务、延迟、系统、SSH banner、
   公钥指纹、RDP 证书、SSH 状态；鼠标悬停任意单元格也会显示详情浮窗。
4. **立即更新**：对勾选的设备逐个解析真实 IP 并更新 hosts（只改行首 IP，保留其余内容）。
5. **SSH 连接**：右键或双击设备。会先写 `~/.ssh/config` 受管块，再 `cmd /k ssh <名称>`。
   受管块放在文件最前面，可覆盖旧的手写同名 Host。
6. **自动更新**：计划任务 `RemoteHostsManager`，默认开机/登录/网络变化/每 2 小时，
   可在「设置…」里调整。
7. **日志区**：拖动操作按钮与「运行日志」之间的分割线可调整高度，最大占窗口 1/3。

## 运行数据

`%LOCALAPPDATA%\RemoteHostsManager\`

| 文件 | 说明 |
|------|------|
| `devices.tsv` | 设备列表（名称/主机名/别名/用户/启用/IP/结果/详情） |
| `settings.ini` | 更新间隔与触发条件 |
| `<exe目录>\logs\update-hosts.log` | 运行日志（跟随 exe：dist 运行时即 `dist\logs\`） |
| `*.ps1` | 每次启动从 exe 释放的脚本副本（不要手改） |

## 计划任务

- 任务名：`RemoteHostsManager`
- 动作：`RemoteHostsManager.exe --task`（静默更新，无窗口）
- 身份：当前用户，最高权限（无需每次弹 UAC）

## 版本号

根目录 `version.ini`：

```ini
version=1.0.0
date=
sequence=
```

- 修改 `version` 即可；`date` 留空用构建当天；`sequence` 留空取 **Git 提交数**（至少 01），也可手动填写；
- 产物：
  - `dist\RemoteHostsManager.exe`（固定名，供部署与计划任务）
  - `dist\RemoteHostsManager-v1.0.0-YYYYMMDD-NN.exe`（带版本号，供 GitHub Release 分发）
- 版本同时写入 exe 属性（文件版本 `1.0.0.0`、产品版本 `v1.0.0-...`），界面副标题也会显示。

## License

MIT License，详见 [LICENSE](LICENSE)。

## SSH 状态与密钥

| 状态 | 含义 |
|---|---|
| `● 可用` | 公钥认证成功 |
| `● 未授权` | 本机有密钥，但设备没有授权 |
| `● 无密钥` | 本机没有 SSH 私钥 |
| `● 无用户` | 设备没配 SSH 用户 |
| `● 拒绝 / ● 超时 / ● 失败` | 连接层问题 |
| `● 未知` | 尚未检测 |

- 检测使用 `ssh -o BatchMode=yes -o NumberOfPasswordPrompts=0`，不弹密码、不爆破；
- 公钥指纹（SHA256）是公开信息，不是私钥，不能用于登录；
- 没有可用密钥时**无法远程更新**，只能通过密码登录一次或本机控制台把公钥加入 `authorized_keys`；
- 右键「复制公钥（去授权）」会复制本机公钥并给出操作命令。

## 说明

- 旧版脚本未纳入本仓库；
- 仓库只包含 `light/`、`full/`、`shared/` 和构建脚本。
