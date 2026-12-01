# 远程主机准备脚本（Remote Hosts Manager）

`script/` 里是一套与具体机器无关的初始化工具，用来把**一台全新的 Linux 主机**配置成
RemoteHostsManager（下称 RHM）可以扫描、写 hosts、查看详情并建立 SSH 连接的状态。

不写死用户名、主机名、IP、网段和发行版；可重复执行，改动前自动备份。

| 文件 | 作用 |
|---|---|
| `setup-linux.sh` | 在 **Linux 目标机**上运行：安装/配置 SSH、公钥、mDNS、防火墙 |
| `Invoke-RemoteSetup.ps1` | 在 **Windows** 上运行：自动找/生成公钥，复制并远程执行上面的脚本，然后验证免密登录 |
| `README.md` | 本文 |

---

## 1. 先搞清楚：发现 ≠ 能远程

RHM 扫描能发现主机、开放端口、SSH banner 和主机密钥指纹——这些**都不需要登录**。
但扫描之后的远程动作，**都必须先能用公钥登录**：

| RHM 动作 | Linux 上没有公钥时 |
|---|---|
| 枚举登录用户 | 做不了，RHM 需要远程执行只读命令 |
| 读取系统 / 内核 | 做不了，只能看到 SSH banner |
| 显示设备状态 | 显示 `● 无密钥` 或 `● 未授权` |
| SSH 连接 | 连不上；RHM 只用 BatchMode，不弹密码 |

所以正确的因果关系是：

> **先在 Linux 上把公钥授权好 → RHM 才能远程执行 → 才能枚举用户、显示 `● 可用`。**

不是「RHM 发现了这个用户，所以没有 `.ssh` 也能远程」；
恰恰相反：**没有 `~/.ssh/authorized_keys`，RHM 就没有远程执行能力**。

---

## 2. 正确顺序：先 Linux 端，后 Windows 端

```
① Windows 生成公钥
        │  公钥是公开信息，可以复制
        ▼
② Linux 端：写入 ~/.ssh/authorized_keys
   + 安装 sshd / avahi + 放行防火墙
        │  ← 这一步必须在 Linux 本地控制台，或当前还能密码 SSH 时完成
        ▼
③ Windows 验证：ssh -o BatchMode=yes 用户@主机.local
        │
        ▼
④ 打开 RHM：添加设备/用户 → 状态 ● 可用 → SSH 连接
```

### 步骤 0：Windows 生成密钥

```powershell
ssh-keygen -t ed25519
Get-Content $env:USERPROFILE\.ssh\id_ed25519.pub
```

私钥留在 Windows，公钥（`ssh-ed25519 AAAA...`）拿去 Linux 授权。

### 步骤 1：在 Linux 端运行 `setup-linux.sh`

```bash
sudo bash setup-linux.sh --user alice --key 'ssh-ed25519 AAAA...'
```

它做四件事：

1. 安装并常驻 `openssh-server`，监听 `22/tcp`；
2. 开启 `PubkeyAuthentication`，把公钥写进目标用户的 `~/.ssh/authorized_keys`；
3. 安装并启用 `avahi-daemon`，让 `<主机名>.local` 可解析；
4. 在 `ufw` / `firewalld` 放行 SSH、mDNS、LLMNR、IGMP。

**这一步完成后，Linux 才具备「被 RHM 远程管理」的条件。**
它需要 Linux 的本地控制台，或当前还能用密码 SSH 登录；没有第三条路。

### 步骤 2：Windows 验证

```powershell
ssh -o BatchMode=yes -o NumberOfPasswordPrompts=0 alice@<主机名>.local "echo RHM_OK"
```

不提示密码并输出 `RHM_OK` 才算成功。

### 步骤 3：打开 RHM 添加设备

设备名称填主机名，主机名填 `<主机名>.local`，SSH 用户填 `alice`。
状态变成 `● 可用` 后，SSH 连接才可用。

### `Invoke-RemoteSetup.ps1` 是什么

它**只是从 Windows 远程执行步骤 1 的跑腿工具**：`scp` 脚本 → `ssh` 执行脚本。
它不能跳过登录，也不能凭空建立信任：

| Linux 当前状态 | 步骤 1 怎么做 |
|---|---|
| 有本地控制台 | 直接在 Linux 上跑 `setup-linux.sh`（最稳） |
| 仍允许密码 SSH | 本地跑，或在 Windows 上跑 `Invoke-RemoteSetup.ps1`（会提示输入密码） |
| 密码已禁用且没有公钥 | **无法远程自举**，只能控制台/IPMI 本地跑；任何远程脚本都绕不过 |

---

## 3. 快速开始（Windows 一条命令，前提是能登录）

在仓库根目录打开 PowerShell：

```powershell
# 把 <IP或主机名>、<用户名> 换成目标机实际值
.\script\Invoke-RemoteSetup.ps1 -TargetHost 192.168.1.50 -TargetUser alice
```

它会依次：

1. 检查本机 `ssh` / `scp`；
2. 没有密钥时生成 `%USERPROFILE%\.ssh\id_ed25519`；
3. 探测公钥是否已授权，并说明本次需要哪些密码；
4. 把 `setup-linux.sh` 复制到目标机 `/tmp/`；
5. 用 `ssh -t` 远程执行步骤 1（sudo 会在终端里要求输入密码）；
6. 用 BatchMode 验证免密登录，并打印 RHM 里应填写的设备信息。

如果 PowerShell 拦截脚本：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\script\Invoke-RemoteSetup.ps1 `
    -TargetHost 192.168.1.50 -TargetUser alice
```

只想先体检、不改动目标机（不需要 sudo）：

```powershell
.\script\Invoke-RemoteSetup.ps1 -TargetHost 192.168.1.50 -TargetUser alice -CheckOnly
```

> `-CheckOnly` 以当前用户运行，会跳过 `sshd -T` 有效配置和防火墙检查；
> 需要完整检查时仍用 `sudo bash setup-linux.sh --check`。

如果目标用户就是 root，或系统没有 `sudo`，加 `-NoSudo`：

```powershell
.\script\Invoke-RemoteSetup.ps1 -TargetHost 192.168.1.50 -TargetUser root -NoSudo
```

想顺便改主机名、启用防火墙、关闭密码登录：

```powershell
.\script\Invoke-RemoteSetup.ps1 -TargetHost 192.168.1.50 -TargetUser alice `
    -RhmName ubuntu-dev -ExtraArgs '--enable-firewall','--disable-password'
```

> `-RhmName` 会执行 `hostnamectl set-hostname`。建议让它与 RHM 里的「设备名称」一致，
> 这样 `<设备名称>.local` 一定解析得到。

---

## 4. 快速开始（手动：直接在 Linux 上跑）

先确保你还能用密码或控制台登录目标机，然后把脚本和公钥送过去：

```bash
# 1) 在 Windows PowerShell 里复制脚本和公钥
scp .\script\setup-linux.sh alice@192.168.1.50:/tmp/
type $env:USERPROFILE\.ssh\id_ed25519.pub | ssh alice@192.168.1.50 "cat > /tmp/rhm.pub"

# 2) 在目标机上执行（会提示 sudo 密码）
ssh -t alice@192.168.1.50
sudo bash /tmp/setup-linux.sh --user alice --key-file /tmp/rhm.pub
```

Linux / macOS 上同理：

```bash
scp script/setup-linux.sh alice@192.168.1.50:/tmp/
ssh -t alice@192.168.1.50 "sudo bash /tmp/setup-linux.sh --user alice --key-file -" \
    < ~/.ssh/id_ed25519.pub
```

也可以直接把公钥当参数传（公钥是公开信息，不是私钥）：

```bash
sudo bash /tmp/setup-linux.sh \
    --user alice \
    --key 'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAA... me@windows'
```

---

## 5. 参数

```
sudo bash setup-linux.sh [选项]
```

| 参数 | 说明 |
|---|---|
| `--user NAME` | 允许登录的用户。默认取 `sudo` 发起者；直接 root 运行时为 root |
| `--key "PUBKEY"` | Windows 公钥，可重复传多个 |
| `--key-file PATH` | 从文件读取公钥（一行一个）；`-` 表示 stdin |
| `--hostname NAME` | 设置系统主机名，建议与 RHM「设备名称」一致 |
| `--create-user` | `--user` 不存在时创建（`useradd -m -s /bin/bash`） |
| `--disable-password` | 关闭 SSH 密码登录；**只有在已存在可用公钥时才生效** |
| `--no-mdns` | 不安装/配置 Avahi |
| `--no-firewall` | 完全不动防火墙 |
| `--enable-firewall` | ufw/firewalld 已安装但未启用时，先放行 SSH 再启用 |
| `--ports LIST` | 额外放行端口，逗号分隔，如 `3389,445,5900/udp` |
| `--no-service-ports` | 不对已运行服务自动放行端口 |
| `--check` | 只检查，不改动（建议 `sudo` 运行以读取完整信息） |
| `--dry-run` | 只打印将执行的操作 |
| `-h, --help` | 帮助 |

默认行为：**保留密码登录**（方便首次引导），只确保公钥认证可用。
需要更严格的机器再显式加 `--disable-password`。

---

## 6. 检查模式

配置完，或接手一台别人装好的机器时：

```bash
sudo bash setup-linux.sh --check --user alice
```

输出会逐项列出：

```
[ OK ] SSH 服务运行中（ssh）
[ OK ] 22/tcp 正在监听
[ OK ] sshd 有效配置：PubkeyAuthentication yes
[ OK ] 用户 alice 的 authorized_keys 中有 1 个公钥
[ OK ] 家目录权限正常（755）
[ OK ] avahi-daemon 运行中（mDNS）
[ OK ] 本机可解析 alice-dev.local -> 192.168.1.50
[ OK ] ufw 已放行 22/tcp
[ OK ] ufw 已放行 5353/udp（mDNS）
[ OK ] ufw 已放行 IGMP（维持 mDNS 多播组）
```

退出码：`0` 表示核心条件全部满足，`1` 表示有核心项缺失。
`--check` 不会修改任何文件。

---

## 7. 在 RHM 里添加这台设备

1. 打开 RHM，扫描或手动添加设备；
2. 设备级字段：
   - **设备名称**：目标机主机名（`hostname` 的输出，不带 `.local`）；
   - **主机名 / FQDN**：`<主机名>.local`；
   - **hosts 别名**：可选，例如 `dev`；
   - **IP**：可留空，交给 mDNS 和 hosts 自动更新；
3. 用户级字段：**SSH 用户**填 `--user` 指定的登录名，**Host 名称**随意（用于 `ssh <名称>`）；
4. 等待状态变成 `● 可用`；
5. 选中用户行 →「SSH 连接」。

Windows 上手动验证：

```powershell
ssh -o BatchMode=yes -o NumberOfPasswordPrompts=0 alice@alice-dev.local "echo RHM_OK"
```

看到 `RHM_OK` 且没有提示密码，就说明 RHM 需要的条件都满足了。

---

## 8. 可选服务（不是 RHM 管理必需）

RHM 只是**展示**这些服务是否存在，不会替你安装：

| 服务 | 端口 | 说明 |
|---|---|---|
| Samba | 137/138/139/445 | 文件共享；装好后脚本会检测到 445/139 并只对局域网放行 |
| xrdp | 3389 | Windows 远程桌面；安装并启动 xrdp 后即可 |
| VNC | 5900 | 装好并监听后自动放行 |
| CUPS | 631 | 打印服务，监听时自动放行 |

只要服务在监听，重跑脚本（或 `--check`）就会看到并补上防火墙规则。
不想自动放行时加 `--no-service-ports`。

---

## 9. 安全说明

- **默认不关闭密码登录**。`--disable-password` 只有在确认已有至少一个公钥时才执行；
  执行后不要断开当前 SSH 会话，先用另一个终端验证免密登录成功再说。
- SSH（22/tcp）始终**全局**放行，避免远程管理把自己锁在门外；
  Samba/RDP/VNC 优先只对**本机非虚拟网卡的局域网网段**放行；识别不到网段时才退回全局并给出警告。
- 所有被修改的文件都留备份：`<文件>.rhm.bak.<时间戳>`。
- `sshd -t` 校验失败会自动回滚 `sshd_config`，不会把 SSH 改到起不来。
- `--dry-run` 可以先看完整操作列表。
- 脚本不读取私钥、不联网、不写死任何主机信息。

> 如果目标机在公网、或使用云厂商安全组，请同时在安全组/路由器上放行 22；
> 本脚本只处理主机内的 `ufw` / `firewalld`。

---

## 10. 支持的系统

| 发行版 | 包管理器 | SSH 包 | mDNS 包 |
|---|---|---|---|
| Ubuntu / Debian | apt | `openssh-server` | `avahi-daemon` |
| Fedora / RHEL / Rocky | dnf/yum | `openssh-server` | `avahi` |
| Arch / Manjaro | pacman | `openssh` | `avahi` |
| openSUSE | zypper | `openssh` | `avahi` |

防火墙自动处理 `ufw` 和 `firewalld`；其他防火墙（纯 nftables、云安全组等）脚本只提示不修改。
已在 Ubuntu 24.04 上验证 `--check`、`--dry-run`、脚本语法和公钥解析逻辑。

---

## 11. 常见问题

| 现象 | 原因 / 处理 |
|---|---|
| RHM 显示 `● 无密钥` | Windows 本机没有 `~/.ssh/id_*` 私钥。运行 `ssh-keygen -t ed25519`，再重跑本脚本 |
| RHM 显示 `● 未授权` | 公钥不在目标用户的 `authorized_keys`。重跑 `Invoke-RemoteSetup.ps1` 或 `--key-file` |
| 本机有 `id_*` 但 RHM 仍连不上 | 私钥带口令，而 RHM 用 BatchMode 无法输入口令。给 RHM 用一把无口令密钥（`ssh-keygen -t ed25519 -N ""`），或确保计划任务身份能访问 ssh-agent |
| RHM 显示 `● 拒绝` | `PubkeyAuthentication no`、用户 shell 是 `nologin`、家目录/authorized_keys 权限过宽、`AllowUsers` 不含该用户，或 root 被 `PermitRootLogin no` 禁止 |
| RHM 显示 `● 超时` | 22 端口被防火墙/安全组/路由器挡住，或 IP 已变化；先 `nc -vz <IP> 22` |
| `.local` 解析不了，IP 能通 | `avahi-daemon` 未运行；ufw 拦了 5353/IGMP；或 Windows 侧 VPN 的 fake-ip 抢答。RHM 会自动过滤 fake-ip，但先确认 Linux 侧 mDNS |
| 改了主机名后 RHM 连不上 | Windows hosts 和 DNS 缓存还是旧值。RHM 里点「立即更新 hosts」，或 `ipconfig /flushdns` |
| RHM 扫描不到 WSL 里的 Linux | WSL2 默认是 NAT 虚拟网络，Windows 网卡和 WSL 不在同一个 /24，而 RHM 按各网卡的 /24 扫描；WSL 的 `.local` 还可能被代理解析成 `198.18.x` fake-ip。WSL 适合验证脚本，不适合作为 RHM 的局域网设备；请用桥接虚拟机/物理机，或手动填 WSL IP（重启会变） |
| Samba/RDP 详情缺失 | 服务没运行（`ss -ltn` 看端口），或端口没放行；重跑脚本会自动补 |
| `sudo: a terminal is required` | 用 `ssh -t`（本仓库的 PowerShell 脚本已带 `-t`） |
| `--check` 退出码为 1 | 看输出里的 `[FAIL]` 行；最常见是没传公钥或 avahi 没起来 |
| 中文系统 ufw 输出「状态： 激活」 | 脚本已兼容中英文 `active/激活` 输出 |
