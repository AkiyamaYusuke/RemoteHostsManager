using System;
using System.IO;
using System.Reflection;

namespace RemoteHosts
{
    // 所有运行路径集中在这里：只依赖 exe 位置和系统目录，不写死盘符
    internal static class AppPaths
    {
        // 运行时数据（设备列表、设置）
        public static string DataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RemoteHostsManager");
            }
        }

        public static string DevicesPath { get { return Path.Combine(DataDir, "devices.tsv"); } }
        public static string SettingsFile { get { return Path.Combine(DataDir, "settings.ini"); } }

        // 日志跟着 exe 走：dist 里的 exe -> dist\logs；部署副本 -> 其所在目录\logs
        public static string LogDir
        {
            get { return Path.Combine(Path.GetDirectoryName(ExePath), "logs"); }
        }

        public static string LogPath { get { return Path.Combine(LogDir, "update-hosts.log"); } }
        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }

        public static string HostsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    "System32\\drivers\\etc\\hosts");
            }
        }

        public static string SshConfigPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh\\config"); }
        }
    }
}
