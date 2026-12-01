# Remote Hosts Manager

局域网远程设备管理器：自动发现设备、维护 hosts、管理 SSH 别名与计划任务。

- 不绑定任何特定设备/用户名/主机名，换机器只需在界面里扫描或编辑；
- 单文件 exe（WPF，原生 C#，运行时不依赖 PowerShell）；主界面普通权限运行，特权操作按需弹 UAC；
- 支持设备多选，勾选哪些设备就更新哪些设备；
- 数据按「设备 / 用户」两层拆分：设备共用名称、主机名/FQDN、hosts 别名、IP、详情；
  每个 SSH 用户单独拥有 SSH 登录名、Host 名称（SSH）和认证状态；
- 设备详情：MAC、开放服务、延迟、系统版本（OS/KERNEL）、SSH banner、公钥指纹、RDP 证书、SSH 密钥状态；
- 点「SSH 连接」写入 `~/.ssh/config` 受管块，并用 `cmd /k ssh <名称>` 直接进入远程 shell。

## 只有一个工程

根目录就是唯一的 WPF/MVVM 工程：默认构建**安装版**；
`build.cmd light` 用同一套代码构建**便携版**（定义 `LIGHT`，跳过安装器）。

| 模式 | 说明 | 产物 |
|---|---|---|
| 默认（`full`） | 安装版：双击进入安装/更新界面，注册卸载项 | `dist\RemoteHostsManager-v*.exe` |
| `light` | 便携版：双击直接运行，不显示安装器 | `dist\RemoteHostsManager-portable-v*.exe` |

两种模式 UI、主题、设置和计划任务行为完全一致，区别只在启动方式和任务指向。

```
RemoteHostsManager/
├─ build.cmd                    ← build.cmd [light|full|all] [release|debug]
├─ build.ps1
├─ README.md  ARCHITECTURE.md  LICENSE  version.ini
├─ App.xaml(.cs)                ← 启动、--task/--uninstall、安装器分流
├─ RemoteHostsManager.csproj    ← 唯一工程（Light/Release/Debug）
├─ Views/                       ← MainWindow、设备/用户编辑、详情/设置/安装窗口
├─ ViewModels/                  ← Main、Device、SshAccount、DeviceEdit、AccountEdit、DeviceDetails、Settings、Installer
├─ Models/                      ← Device（设备级）、SshAccount（用户级）、Settings
├─ Services/                    ← IEngine / IInstaller / IDialogService 及实现
├─ Engine/                      ← 原生引擎（解析、任务、SSH、扫描、详情）
├─ Storage/                     ← devices.tsv（v2：设备行 + 用户行）读写与旧格式迁移
├─ Common/                      ← ObservableObject、RelayCommand、AppPaths、ThemeManager
├─ Converters/                  ← 状态 → 颜色
├─ Themes/                      ← Light/Dark 画刷与控件样式
├─ assets/  tools/
├─ dist/                        ← 构建产物
└─ legacy/light-winforms/       ← 旧的 WinForms + PowerShell 实现（已冻结，仅归档）
```

> 旧的 WinForms 实现已归档到 `legacy/light-winforms/`，不参与编译、不再维护。

## 构建

```bat
cd /d <项目根目录>
build.cmd                :: full + release
build.cmd light          :: 便携版（双击直接运行）
build.cmd full           :: 安装版（双击进入安装/更新）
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

- 双击 `build.cmd` 默认编安装版；窗口会在结束时停住方便看结果。
- 产物都在根目录 `dist\`：
  - `dist\RemoteHostsManager-v1.0.0-YYYYMMDD-NN.exe`（安装版，默认）
  - `dist\RemoteHostsManager-portable-v1.0.0-YYYYMMDD-NN.exe`（便携版，`build.cmd light`）
  - 同一版本重复构建会覆盖同名文件；**历史版本保留**——计划任务可能仍指向旧文件，
    启动新 exe 后会自动改指，之后可手动清理旧版本。
- 依赖：.NET SDK（`dotnet build`）或 Visual Studio 的 MSBuild；运行时不依赖 PowerShell。
  - 安装版使用 `Release` / `Debug` 配置；
  - 便携版使用 `Light` / `LightDebug` 配置（定义 `LIGHT`）。

## 运行与安装

**便携版（`build.cmd light`）**：双击直接进入主界面，不显示安装器；计划任务指向这个 exe 自身。
适合放在任意目录直接运行，不需要安装。

**安装版（默认）首次运行 = 安装**

双击 `dist\RemoteHostsManager-v....exe`（或任何尚未安装位置的安装版 exe）会请求管理员权限并打开安装程序：

- 默认安装到 `C:\Program Files\RemoteHostsManager`，可直接改路径（例如换成 D 盘）或点「浏览…」；
- 可选「开始菜单快捷方式」「桌面快捷方式」「安装完成后运行程序」（默认勾选）；
- 点「安装 / 更新」后显示进度条，完成后注册计划任务并指向安装目录中的
  `<安装目录>\RemoteHostsManager.exe`；
- 默认安装完成后直接启动安装副本并关闭安装程序；不勾选则安装完退出，
  以后从快捷方式或安装目录启动。

**更新**：构建/下载新版本后双击新 exe，再次进入安装程序，点「更新」覆盖安装目录中的版本。

**卸载**：Windows「设置 → 应用 → 已安装的应用 → Remote Hosts Manager」
（命令 `<安装目录>\RemoteHostsManager.exe --uninstall`）。会删除快捷方式、注册项和安装副本，
**保留** `%LOCALAPPDATA%\RemoteHostsManager` 中的设备数据与设置。

**开发 / 便携运行**：

- 便携版直接双击即可；
- 安装版也可以临时加参数跳过安装：

```bat
dist\RemoteHostsManager-v....exe --portable
```

- `--portable`：跳过安装界面，直接运行当前 exe；
- `--no-task`：不检查/修复计划任务。

## 权限模型

- 主界面以**普通权限**运行（`asInvoker`），全局快捷键（例如截图工具的 F1）不会被 UIPI 拦截；
- 只在真正需要管理员的操作时请求 UAC：
  - 手动更新 hosts；
  - 应用设置 / 修复重建计划任务 / 暂停恢复任务；
  - 清空日志；
  - 安装、更新、卸载。
- 计划任务本身以“最高权限”运行，定时更新 hosts 不需要 UAC；
- 进入应用时会自动检查计划任务：**缺失或指向旧路径时自动请求一次 UAC 注册/修复**；
  任务正常时不会弹；
- 安装程序会自行请求管理员权限，安装完成后启动的主界面仍是普通权限。

## 自启动

- 不使用 Windows 服务，也不扫描/搜索固定路径；
- 安装时注册标准的任务计划程序任务 `RemoteHostsManager`，动作是安装目录中的 exe + `--task`；
- 触发器：开机、登录、网络变化、可选的定时间隔，全部由系统按标准方式启动；
- 安装副本启动时会把任务校正到自身路径；卸载时删除该任务。

## 使用

1. **扫描设备**：探测局域网（ARP + 22/445/3389 端口 + NetBIOS/反向 DNS/mDNS），
   找到的设备默认**不勾选**，勾选后参与更新；扫描会带上 MAC 和服务。
   对开放 SSH 的设备，还会用**已有可用密钥**执行只读命令列出登录用户
   （root + UID>=1000 且有登录 shell），每个用户单独一行、默认未启用。
   没有可用密钥时无法远程枚举用户，只能手动添加。
2. **设备块（设备 / 用户两层）**：一台设备 = 一个设备块，块内按 SSH 用户数展开子行。
   - 设备级字段（所有用户共用）：**启用、设备名称、别名（hosts）、主机名/FQDN、IP、设备详情**，
     只在设备块里显示一次并纵向居中；最近一次 hosts 更新结果放在设备名悬停提示里；
   - 用户级字段（每个用户一行）：**SSH 用户、Host 名称、SSH 状态**。
   一个设备只有一个勾选框，勾选/取消作用于整台设备。同一设备内 SSH 用户不可重复。
3. **编辑**：
   - 双击用户行或右键 →「编辑用户…」：修改该用户的 SSH 用户与 Host 名称；
   - 双击设备名或右键设备 →「编辑设备…」：修改设备名称、主机名/FQDN、hosts 别名、启用状态；
     右键设备还可「添加 SSH 用户…」「删除设备」。
   hosts 别名是设备级共享字段（hosts 是「IP ↔ 名称」映射，与登录用户无关），
   用逗号或空格分隔、不能混用。
4. **操作**：点击用户行选中，工具栏「SSH 连接」「删除」分别作用于选中用户 / 选中设备；
   右键用户行有编辑、详情、SSH、复制命令、复制公钥、打开 SSH 配置、清理同名块、删除该用户等。
5. **设备详情**：右键 →「设备详情…」，可刷新并查看 MAC、服务、延迟、系统、SSH banner、
   公钥指纹、RDP 证书、SSH 状态；鼠标悬停设备单元格也会显示摘要浮窗。
6. **立即更新 hosts**：对勾选的设备解析 IP；每台设备只写一行 hosts，
   别名取设备级别名字段，不会因为用户多而重复追加。
7. **SSH 连接**：右键或工具栏。会按**当前用户行**的 SSH 用户和 Host 名称写入
   `~/.ssh/config` 受管块，再 `cmd /k ssh <Host 名称>`，进入该用户。
   受管块放在文件最前面，可覆盖旧的手写同名 Host。
8. **自动更新**：计划任务 `RemoteHostsManager`，默认开机/登录/网络变化/每 2 小时；
   点标题栏右上角的齿轮打开设置，修复/重建、暂停/恢复都在设置页的「计划任务」区。
9. **日志区**：拖动设备列表与「运行日志」之间的分割线可调整高度，最大占窗口 1/3。
10. **布局**：设置和窗口按钮在标题栏右上角；状态条最右端是刷新图标
    （只重新读取设备/任务状态/日志）；列宽默认按内容自动计算，窗口变化时重新适配；
    **拖动表头列边界可手动调整列宽**，表头与所有设备行同步；别名过多时限制列宽并换行；
    表头与单元格内容居中，仅「设备详情」左对齐；
    「立即更新 hosts」「打开 hosts」在设置 →「手动操作」，
    更新会立即解析 IP 并写入 hosts，但不会重建计划任务。

## 主题

设置 →「主题」：三个带图标的方块按钮 **亮色 / 暗色 / 跟随系统**，默认「跟随系统」。

- 点选立即预览；点「确定」保存到 `settings.ini` 的 `Theme=`，点「取消」还原；
- 「跟随系统」读取 Windows 的应用主题，并每 3 秒检查一次，系统切换时自动跟随；
- 暗色覆盖主窗口、表格、输入框、下拉框（含展开列表）、复选框、日志、右键菜单和标题栏。

## 运行数据

`%LOCALAPPDATA%\RemoteHostsManager\`

| 文件 | 说明 |
|------|------|
| `devices.tsv` | 设备与用户列表（v2：`D` 设备行 + 紧随其后的 `U` 用户行；旧格式启动时自动迁移并备份为 `.v1.bak`） |
| `settings.ini` | 更新间隔与触发条件 |
| `<exe目录>\logs\update-hosts.log` | 运行日志（跟随 exe：dist 运行时即 `dist\logs\`） |

## 计划任务

- 任务名：`RemoteHostsManager`
- 动作：安装目录中的 `RemoteHostsManager.exe --task`（静默更新，无窗口）；便携/开发模式才指向当前 exe
- 身份：当前用户，最高权限（无需每次弹 UAC）

## 版本号

根目录 `version.ini`：

```ini
version=1.0.0
date=
sequence=
```

- 修改 `version` 即可；`date` 留空用构建当天；`sequence` 留空取 **Git 提交数**（至少 01），也可手动填写；
- 产物：都在 `dist\`，带版本号，直接运行
  - `dist\RemoteHostsManager-v1.0.0-YYYYMMDD-NN.exe`（安装版）
  - `dist\RemoteHostsManager-portable-v1.0.0-YYYYMMDD-NN.exe`（便携版）
  - 不同版本的历史产物会保留：计划任务可能还指向旧文件，启动新 exe 后自动改指；
  - 计划任务指向的是你**最后一次启动的那份 exe**，无需任何部署步骤。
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

- 旧版 WinForms + PowerShell 实现位于 `legacy/light-winforms/`，已冻结，不再构建；
- 仓库是单工程结构，根目录即 WPF 工程；便携版只是同一个工程的 `Light` 配置。
- `dist/` 是唯一产物目录，不再有 `full/`、`light/` 子目录。
