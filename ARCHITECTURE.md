# 架构

单工程 WPF + MVVM，全部逻辑为原生 C#，**运行时不依赖 PowerShell**。

- 默认构建：安装版（双击进入安装/更新）。
- `build.cmd light`：同一套代码的便携版（定义 `LIGHT`，双击直接运行，不显示安装器）。

## 结构（MVVM 分层）

```
RemoteHostsManager/
├─ App.xaml(.cs)              应用入口；--task、--uninstall、安装器分流
├─ app.manifest               主界面 asInvoker，特权操作按需 UAC
├─ RemoteHostsManager.csproj  唯一工程（Light/Release/Debug 配置）
├─ Views/                     界面层
│  ├─ MainWindow.xaml         自定义标题栏、状态条、设备/用户表格、日志
│  ├─ DeviceEditWindow.xaml   编辑设备（设备级字段）
│  ├─ AccountEditWindow.xaml  编辑 SSH 用户（用户级字段）
│  ├─ DeviceDetailsWindow.xaml 设备详情
│  ├─ SettingsWindow.xaml     主题、计划任务、手动操作
│  ├─ InstallWindow.xaml      首次运行/更新时的安装界面
│  ├─ MessageDialogWindow.xaml 主题化提示/错误/确认对话框（替代 MessageBox）
│  └─ FolderPickerWindow.xaml 主题化文件夹选择器（替代 FolderBrowserDialog）
├─ ViewModels/                视图模型层
│  ├─ MainViewModel.cs        状态、命令、校验、扫描（新增/刷新）、设备清单、任务管理
│  ├─ DeviceViewModel.cs      一台设备（设备级字段 + 用户列表）
│  ├─ SshAccountViewModel.cs  设备上的一个 SSH 用户（表格子行）
│  ├─ DeviceEditViewModel.cs  设备编辑
│  ├─ AccountEditViewModel.cs 用户编辑
│  ├─ DeviceDetailsViewModel.cs
│  ├─ SettingsViewModel.cs
│  ├─ InstallerViewModel.cs   安装进度、路径、快捷方式
│  └─ IntervalOption.cs
├─ Models/                    领域模型（按设备 / 用户分层）
│  ├─ Device.cs               设备：名称、主机名、hosts 别名、IP、详情、Accounts
│  ├─ SshAccount.cs           用户：登录名、Host 名称、认证状态
│  └─ Settings.cs
├─ Services/                  接口与适配
│  ├─ IEngine.cs / NativeEngineService.cs
│  ├─ IInstaller.cs / WindowsInstaller.cs  安装、快捷方式、卸载注册项
│  ├─ IDialogService.cs / WpfDialogService.cs
├─ Engine/NativeEngine.cs     hosts 更新（按设备）、名称解析（mDNS/DNS/LLMNR/NBNS）、
│                             计划任务（COM）、SSH 别名与探测、扫描/刷新、
│                             只读设备清单（ARP/邻居表，含无管理端口的手机等）、用户枚举、详情
├─ Storage/DeviceStore.cs     devices.tsv v2 读写、旧格式迁移、别名规范化
├─ Common/                    ObservableObject、RelayCommand、AppPaths、ThemeManager
├─ Converters/                状态 → 颜色
├─ Themes/
│  ├─ Light.xaml / Dark.xaml  两套画刷
│  └─ Styles.xaml             控件样式（全部 DynamicResource）
├─ assets/  tools/  dist/
└─ legacy/light-winforms/     旧 WinForms + PowerShell 实现（冻结，仅归档）
```

## 构建

```bat
build.cmd                   :: 安装版（默认）
build.cmd light             :: 便携版
build.cmd all               :: 两个都编
```

- 需要 .NET SDK（`dotnet build`）或 Visual Studio 的 MSBuild；
- 产物都在根目录 `dist\`：
  - `RemoteHostsManager-v<版本>.exe`：安装版；
  - `RemoteHostsManager-portable-v<版本>.exe`：便携版；
- 版本号来自 `version.ini`，同时写入 exe 属性；
- 历史版本保留（计划任务可能仍指向旧文件，启动新 exe 后自动改指）。

## 数据模型：设备与用户

一台设备（`Device`）拥有 0..N 个 SSH 用户（`SshAccount`），字段严格按归属拆分：

| 层级 | 字段 | 说明 |
|---|---|---|
| 设备 | `Enabled`、`Name`、`Hostname` | 启用状态、显示名称、主机名/FQDN |
| 设备 | `Extra` | hosts 别名（`IP ↔ 名称` 映射，与登录用户无关） |
| 设备 | `LastIp`、`Mac`、`Services`、`Rtt`、`Os`、`Kernel`、`RdpCert`、`SshBanner`、`HostKey`、`LastSeen` | 探测到的设备详情 |
| 设备 | `LastResult` | 最近一次 hosts 更新结果 |
| 用户 | `User`、`Alias` | SSH 登录名、`~/.ssh/config` 的 Host 名称 |
| 用户 | `SshAuth`、`SshErr` | 公钥认证状态与错误 |

界面把这层关系直接映射成表格：一个设备块 = 一个大行，用户列表决定块内子行数；
设备级单元格纵向居中（天然合并），用户级单元格每行一份，不使用叠加层或重复数据。

持久化格式 `devices.tsv` v2 与模型一致：

```
# RemoteHostsManager devices v2
D  <enabled> <name> <hostname> <extra> <lastIp> ...
U  <user> <alias> <sshAuth> <sshErr>
```

`U` 行属于最近一个 `D`。旧版「每行 = 设备 + 用户」的平铺格式在首次加载时自动迁移：
按主机名归并设备、合并各行的 hosts 别名、用户并入 `Accounts`，原文件备份为 `devices.tsv.v1.bak`。

## 多用户设备

- 扫描设备时，如果本机已有可用密钥，会通过 `ssh` 执行只读命令列出
  `root` 和 `UID >= 1000` 且 shell 可登录的用户，按用户补充子行，
  并对未知状态的用户做一次密钥认证探测。
- 没有可用密钥时无法远程枚举用户，可右键设备 →「添加 SSH 用户…」手动添加。
- hosts 更新按设备进行：一次解析、别名取设备级 `Extra`、只写一行。
- SSH 连接使用当前用户行的 `User` + `Alias` 写 `~/.ssh/config` 受管块。
- 删除设备会连同其全部用户一起移除；右键用户行可只删除单个用户。

## 扫描与设备清单

- **常规扫描**（`NativeEngine.DiscoverLines`）并行探测 ARP/邻居表中的主机，只返回至少开放一个
  管理端口（22/445/139/3389/5900/5985/5986）的设备；已在列表中的设备不重复添加，而是刷新
  `LastIp` / `Mac` / `Services` / `LastSeen`，提示「新增 X 台 / 刷新 Y 台」。
- 扫描在后台线程执行，MainViewModel 用 `async/await` + `IProgress<string>` 接收增量结果；
  扫描进度窗立即出现，完成后原地显示结果。
- `PrimeArp` 复用单个 UDP socket 触发 ARP；NetBIOS 查询走 UDP 137（500ms）；反向 DNS 限时 1.2 秒；
  扫描取名 mDNS 限时 350ms；22/3389 失败重试一次，其余端口只试一次。
- **设备清单**（`NativeEngine.InventoryLines`）只读 ARP/邻居表，包含没有任何管理端口的设备
  （手机、平板、路由器等）以及已管理设备（标记「已管理」仅展示）；只存在于
  `MainViewModel.Inventory`，不写入 `devices.tsv`，勾选框禁用，不参与 hosts / SSH / 删除等管理操作。
  扫描时第一台设备出现后隐藏覆盖层，后续设备逐台追加。

## 启动参数

| 参数 | 说明 |
|---|---|
| `--task` | 只更新 hosts 后退出（计划任务使用） |
| `--no-task` | 启动时不检查/修复计划任务，便于开发或便携运行 |
| `--uninstall` | 卸载安装副本（由 Windows「已安装的应用」调用；便携版不处理） |
| `--portable` | 跳过安装界面，直接运行当前 exe（便携版始终如此） |

## 权限模型

- 主界面/安装界面都以 `asInvoker` 清单运行；需要管理员时由 `PrivilegedOperations`
  通过 `runas` 启动同一 exe 的一次性 `--elevated` 子命令（更新 hosts、注册任务、启停任务、清日志）；
- 安装/卸载由自身重新启动为管理员进程执行；
- 计划任务以最高权限运行，`--task` 更新 hosts 不需要 UI 提权；
- 启动时会检查任务：缺失或指向旧路径才自动请求一次 UAC 注册/修复，正常时静默；
- 因此普通使用时（浏览、扫描、SSH、主题）不会有 UAC，F1 等全局快捷键正常。

## 两个构建的区别

| | 安装版（默认） | 便携版（`light`） |
|---|---|---|
| 编译配置 | Release / Debug | Light / LightDebug（定义 `LIGHT`） |
| 双击 exe | 进入安装/更新界面 | 直接进主界面 |
| 计划任务指向 | 安装目录中的副本 | 当前 exe 自身 |
| 卸载项 | 写入 | 不写入 |

两者共用 `%LOCALAPPDATA%\RemoteHostsManager`（设备与设置）和计划任务名
`RemoteHostsManager`，同一时间使用其中一个。
