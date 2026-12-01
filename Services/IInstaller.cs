using System;

namespace RemoteHosts
{
    // 安装/卸载本机副本：复制 exe、快捷方式、卸载注册项、文件清理
    internal interface IInstaller
    {
        string CurrentExe { get; }
        string DefaultDir { get; }
        string InstalledDir { get; }
        string InstalledExe { get; }
        bool IsInstalled { get; }
        bool IsRunningInstalled { get; }

        void Install(string targetDir, bool startMenu, bool desktop, Action<int, string> progress);

        // UI 卸载：删除快捷方式、注册项和已安装副本；若正在运行安装副本，则安排重启后删除
        void Uninstall();

        // 卸载程序（--uninstall）：删除后立即退出，由后台命令删除自身文件
        void UninstallForExit();
    }
}
