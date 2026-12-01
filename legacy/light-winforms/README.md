# Legacy：WinForms + PowerShell 版（已冻结）

这里是旧版 `light` 的实现（WinForms 壳 + 内嵌 PowerShell 脚本）。
它已被 **同一套 WPF/MVVM 代码编译出的便携版 light** 取代，仅作归档保留，不再构建、不再维护。

当前 `light` 版：

- 与 `full` 共用 `full/RemoteHostsManager.csproj`；
- 以 `-c Light`（定义 `LIGHT`）编译；
- 双击直接运行主界面，不显示安装器；
- UI、主题、设置、计划任务行为与 full 完全一致。

旧实现仅保留用于查阅历史，不要在此继续加功能。
