# Remote Hosts Manager

局域网远程设备管理器：自动发现设备、维护 hosts、管理 SSH 别名与计划任务。

- 不绑定特定设备/用户名/主机名，换机器只需在界面里扫描或编辑；
- 单文件 exe（WPF，原生 C#，运行时不依赖 PowerShell）；主界面普通权限运行，特权操作按需弹 UAC；
- 支持设备多选，勾选哪些设备就更新哪些；
- 设备 / 用户两层数据：设备共用名称、主机名/FQDN、hosts 别名、IP、详情；每个 SSH 用户单独拥有登录名、Host 名称和认证状态；
- 设备详情：MAC、开放服务、延迟、系统版本、SSH banner、公钥指纹、RDP 证书、SSH 密钥状态；
- 点「SSH 连接」写入 `~/.ssh/config` 受管块，并用 `cmd /k ssh <名称>` 进入远程 shell。

## 构建

默认构建**安装版**；`build.cmd light` 构建**便携版**（定义 `LIGHT`，跳过安装器）。两者 UI、设置和计划任务行为一致，只在启动方式和任务指向上不同。

| 模式 | 说明 | 产物 |
|---|---|---|
| 默认（`full`） | 安装版：双击进入安装/更新界面，注册卸载项 | `dist\v<version>\RemoteHostsManager-v*.exe` |
| `light` | 便携版：双击直接运行，不显示安装器 | `dist\v<version>\RemoteHostsManager-portable-v*.exe` |

```bat
build.cmd                :: full + release
build.cmd light          :: 便携版（双击直接运行）
build.cmd full           :: 安装版（双击进入安装/更新）
build.cmd all            :: 两个都编
build.cmd light debug    :: 调试构建
```

- 双击 `build.cmd` 默认编安装版，结束时停在窗口里方便看结果。
- PowerShell 里可直接传位置参数：`.\build.ps1 light`、`.\build.ps1 light debug`；
  cmd 里不能直接跑 `.ps1`，或用 `powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1 light`。
- 产物按版本分目录：`dist\v<version>\`（如 `dist\v1.0.0\`），文件名仍带完整版本号；
  同一版本重复构建会覆盖同名文件，历史构建保留（计划任务可能仍指向旧文件，启动新 exe 后自动改指）。
- 依赖 .NET SDK（`dotnet build`）或 Visual Studio 的 MSBuild；运行时不依赖 PowerShell。
  - 安装版使用 `Release` / `Debug` 配置；
  - 便携版使用 `Light` / `LightDebug` 配置（定义 `LIGHT`）。

## 目录

```
RemoteHostsManager/
├─ build.cmd  build.ps1
├─ App.xaml(.cs)                ← 启动、--task/--uninstall、安装器分流
├─ RemoteHostsManager.csproj
├─ Views/                       ← MainWindow、设备/用户编辑、详情/设置/安装窗口
├─ ViewModels/                  ← Main、Device、SshAccount、DeviceEdit、AccountEdit、DeviceDetails、Settings、Installer
├─ Models/                      ← Device（设备级）、SshAccount（用户级）、Settings
├─ Services/                    ← IEngine / IInstaller / IDialogService 及实现
├─ Engine/                      ← 原生引擎（解析、任务、SSH、扫描、详情）
├─ Storage/                     ← devices.tsv 读写与旧格式迁移
├─ Common/                      ← ObservableObject、RelayCommand、AppPaths、ThemeManager
├─ Converters/  Themes/  assets/  tools/
├─ script/                      ← 远程 Linux 主机准备脚本（SSH 公钥 / mDNS / 防火墙）
└─ dist/v<version>/             ← 构建产物（按版本分目录）
```

## 运行与安装

**便携版**：双击直接进入主界面，不显示安装器，计划任务指向该 exe 自身。

**安装版首次运行 = 安装**

双击安装版 exe 会请求管理员权限并打开安装程序：

- 默认安装到 `C:\Program Files\RemoteHostsManager`，可改路径或「浏览…」；
- 可选「开始菜单快捷方式」「桌面快捷方式」「安装完成后运行程序」（默认勾选）；
- 安装完成后注册计划任务并指向安装目录中的 exe，默认直接启动。

**更新**：双击新版本 exe，再次进入安装程序点「更新」覆盖。

**卸载**：设置 → 应用 → Remote Hosts Manager（或 `<安装目录>\RemoteHostsManager.exe --uninstall`），
会删除快捷方式、注册项和安装副本，**保留** `%LOCALAPPDATA%\RemoteHostsManager` 中的设备数据与设置。

**开发 / 便携运行**：安装版可加参数跳过安装：

- `--portable`：跳过安装界面，直接运行当前 exe；
- `--no-task`：不检查/修复计划任务。

## 权限模型

- 主界面以**普通权限**运行（`asInvoker`），全局快捷键不会被 UIPI 拦截；
- 仅在这些操作请求 UAC：手动更新 hosts、应用设置/修复任务/暂停恢复、清空日志、安装/更新/卸载；
- 计划任务以「最高权限」运行，定时更新 hosts 不需要 UAC；
- 启动时自动检查计划任务，缺失或指向旧路径时请求一次 UAC 注册/修复，任务正常时不会弹。

## 自启动与计划任务

- 不使用 Windows 服务，也不扫描固定路径；
- 注册任务计划程序任务 `RemoteHostsManager`，动作为 exe + `--task`（静默更新，无窗口）；
- 触发器：开机、登录、网络变化、可选的定时间隔；
- 安装副本启动时把任务校正到自身路径；卸载时删除该任务；
- 便携 / 开发模式下任务指向当前 exe。

## 使用

1. **扫描设备**：点击后立即显示进度窗口，扫描在后台线程执行，界面不阻塞；发现设备时实时更新状态，
   完成后原地显示结果。探测局域网（ARP + 22/445/3389 端口 + NetBIOS/反向 DNS/mDNS），默认**不勾选**。
   已在列表中的设备**不重复添加**，会刷新 IP、MAC、开放服务和最后发现时间；结果提示「新增 X 台 / 刷新 Y 台」。
   对开放 SSH 的设备，会用**已有可用密钥**执行只读命令列出登录用户（root + UID>=1000 且有登录 shell），
   每个用户单独一行、默认未启用；没有可用密钥时无法远程枚举，只能手动添加。
2. **设备清单**：点击后立即展开面板；第一台设备出现后撤掉覆盖动画，后续设备**逐台追加**，无需等全量扫描完成。
   只读列出 ARP/邻居表中的局域网设备（含手机、平板、路由器等；已管理的设备标记为「已管理」仅作展示），
   显示名称、主机名/IP、MAC、开放服务、系统/Banner、可管理性和发现时间；勾选框禁用，
   不参与 hosts、SSH、删除等管理操作；扫描期间「清空」禁用。
3. **设备 / 用户两层**：一台设备 = 一个设备块，块内按 SSH 用户展开子行。
   - 设备级（所有用户共用）：**启用、设备名称、别名（hosts）、主机名/FQDN、IP、设备详情**；
   - 用户级（每个用户一行）：**SSH 用户、Host 名称、SSH 状态**。
   一个设备只有一个勾选框，作用于整台设备；同一设备内 SSH 用户不可重复。
4. **编辑**：双击用户行编辑用户；双击设备名编辑设备，右键还可「添加 SSH 用户…」「删除设备」。
   hosts 别名是设备级共享字段，用逗号或空格分隔、不能混用。
5. **操作**：选中用户行后，工具栏「SSH 连接」「删除」分别作用于选中用户 / 选中设备；
   右键用户行有编辑、详情、SSH、复制命令、复制公钥、打开 SSH 配置、清理同名块、删除该用户等。
6. **设备详情**：右键「设备详情…」可刷新并查看 MAC、服务、延迟、系统、SSH banner、公钥指纹、RDP 证书、SSH 状态；悬停设备单元格也会显示摘要。
7. **立即更新 hosts**：对勾选的设备解析 IP，每台设备只写一行，别名取设备级别名字段。
8. **SSH 连接**：按**当前用户行**的 SSH 用户和 Host 名称写入 `~/.ssh/config` 受管块，再 `cmd /k ssh <Host 名称>`；
   受管块放在文件最前面，可覆盖旧的手写同名 Host。
9. **自动更新**：计划任务 `RemoteHostsManager`，默认开机/登录/网络变化/每 2 小时；设置页「计划任务」区可修复/重建、暂停/恢复。
10. **布局**：设置和窗口按钮在标题栏右上角；状态条最右端刷新图标只重读设备/任务/日志；
   列宽默认自动计算，**拖动表头列边界可手动调整**；「立即更新 hosts」「打开 hosts」在设置 →「手动操作」。

## 远程主机准备

`script/` 提供一套与具体机器无关的初始化脚本。正确顺序是**先 Linux 端，后 Windows/RHM**：

1. **Windows 端**先生成密钥：`ssh-keygen -t ed25519`，公钥待用。
2. **Linux 端**运行 `setup-linux.sh`：安装并启用 OpenSSH、把 Windows 公钥写入 `authorized_keys`、启用 Avahi(mDNS)、放行防火墙。这一步需要 Linux 控制台，或当前仍允许密码 SSH。
3. **Windows 端**验证 `ssh -o BatchMode=yes 用户@<主机名>.local`，再打开 RHM 添加设备。
4. `Invoke-RemoteSetup.ps1` 是可选的「远程跑腿工具」：当 Linux 仍允许密码 SSH 时，由它从 Windows 复制并执行第 2 步；它不能替代第 2 步，也无法在密码已禁用且无公钥时远程自举。

Linux 端用法：

```bash
sudo bash script/setup-linux.sh --user alice --key 'ssh-ed25519 AAAA...'
```

Windows 端代为执行（会提示输入 SSH/sudo 密码）：

```powershell
.\script\Invoke-RemoteSetup.ps1 -TargetHost 192.168.1.50 -TargetUser alice
```

没有公钥时，RHM 只能发现主机和开放端口，无法枚举用户、读取系统信息或建立 SSH 连接。
详细步骤、参数、检查模式见 [script/README.md](script/README.md)。

## 主题

设置 →「主题」：**亮色 / 暗色 / 跟随系统**，默认跟随系统。点选立即预览，「确定」保存到 `settings.ini`，「取消」还原；
只有修改计划任务相关设置（间隔 / 开机 / 登录 / 网络变化）时，点「确定」才会请求管理员权限；仅切换主题不会弹 UAC。
「跟随系统」监听系统 `WM_SETTINGCHANGE`（`ImmersiveColorSet`）事件，切换时立即跟随，不做轮询；
暗色覆盖窗口、表格、输入框、下拉框、复选框、日志、右键菜单和标题栏。
提示 / 错误 / 确认对话框使用项目内自定义主题对话框（圆角卡片、主题化图标与按钮），
安装页的文件夹选择也使用项目内主题化选择器，不再使用系统 `MessageBox` / `FolderBrowserDialog`。

## 运行数据

`%LOCALAPPDATA%\RemoteHostsManager\`

| 文件 | 说明 |
|------|------|
| `devices.tsv` | 设备与用户列表（v2：`D` 设备行 + `U` 用户行；旧格式启动时自动迁移并备份为 `.v1.bak`） |
| `settings.ini` | 更新间隔与触发条件 |
| `<exe目录>\logs\update-hosts.log` | 运行日志（跟随 exe：`dist\v<version>\` 运行时即 `dist\v<version>\logs\`） |

## 版本号

根目录 `version.ini`：

```ini
version=1.0.1
date=
sequence=
```

- 修改 `version` 即可；`date` 留空用构建当天；`sequence` 留空时按当前版本独立计数，新版本从 `01` 开始，
  按 `dist/v<version>` 已有产物递增，也可手动填写；
- 版本同时写入 exe 属性（文件版本 `1.0.0.0`、产品版本 `v1.0.1-...`），界面副标题也会显示。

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
- 没有可用密钥时**无法远程更新**，只能通过密码登录一次或本机控制台把公钥加入 `authorized_keys`。

## License

MIT License，详见 [LICENSE](LICENSE)。
