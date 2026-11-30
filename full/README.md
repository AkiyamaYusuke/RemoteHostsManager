# 完整版（full）

目标：**原生实现、不依赖 PowerShell**，用于禁用 PowerShell / 杀软严格的环境，并承载更完整的功能。

规划：

- hosts 读写、IP 解析、SSH 别名与启动、计划任务注册全部用 C# 原生实现；
- 扫描、详情采集（banner / host key / RDP 证书 / mDNS）逐步原生化；
- UI 继续用 WinForms（csc 可直接构建），后续可视情况升级。

当前状态：**占位**。`src/Launcher.cs` 实现后，根目录的 `build.cmd full` 即可产出 `full\dist\RemoteHostsManager.exe`。

开发顺序建议：

1. hosts 更新 + 计划任务注册（schtasks / COM）；
2. SSH 别名、启动、密钥检测；
3. 设备扫描与详情采集；
4. mDNS 解析（原生 UDP 5353）。
