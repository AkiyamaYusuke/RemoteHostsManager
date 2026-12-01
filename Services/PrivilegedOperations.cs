using System;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;

namespace RemoteHosts
{
    // 普通权限 UI 调用的特权操作：需要时以管理员身份重新启动自身执行一次性命令
    internal static class PrivilegedOperations
    {
        public static bool IsAdmin
        {
            get
            {
                try
                {
                    using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    {
                        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                    }
                }
                catch { return false; }
            }
        }

        public static int UpdateHosts()
        {
            if (IsAdmin) return NativeEngine.Update();
            return RunElevated("--elevated update");
        }

        public static int RegisterTask(string exePath, int intervalHours, bool boot, bool logon, bool network)
        {
            if (IsAdmin)
            {
                return NativeEngine.RegisterTask(BuildTaskArgs(exePath, intervalHours, boot, logon, network));
            }

            string args = "--elevated register \"" + exePath + "\" "
                        + intervalHours + " "
                        + (boot ? 1 : 0) + " "
                        + (logon ? 1 : 0) + " "
                        + (network ? 1 : 0);
            return RunElevated(args);
        }

        public static int SetTaskEnabled(bool enabled)
        {
            if (IsAdmin)
            {
                try { NativeEngine.SetTaskEnabled(enabled); return 0; }
                catch { return 1; }
            }
            return RunElevated("--elevated enable-task " + (enabled ? 1 : 0));
        }

        public static int UnregisterTask()
        {
            if (IsAdmin) return NativeEngine.UnregisterTask();
            return RunElevated("--elevated unregister-task");
        }

        public static int ClearLog()
        {
            if (IsAdmin)
            {
                try
                {
                    Directory.CreateDirectory(AppPaths.LogDir);
                    File.WriteAllText(AppPaths.LogPath, "");
                    return 0;
                }
                catch { return 1; }
            }
            return RunElevated("--elevated clear-log");
        }

        // 等待提权子进程完成，返回其退出码；用户取消 UAC 或失败返回 -1
        public static int RunElevated(string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(AppPaths.ExePath, arguments);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                using (Process p = Process.Start(psi))
                {
                    if (p == null) return -1;
                    if (!p.WaitForExit(120000))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        // 启动一个提权实例但不等待（安装界面、卸载进度由子进程自己处理）
        public static bool StartElevated(string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(AppPaths.ExePath, arguments);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        public static string BuildTaskArgs(string exePath, int intervalHours, bool boot, bool logon, bool network)
        {
            return " -ExePath \"" + exePath + "\""
                 + " -IntervalHours " + intervalHours
                 + " -Boot " + (boot ? 1 : 0)
                 + " -Logon " + (logon ? 1 : 0)
                 + " -Network " + (network ? 1 : 0);
        }
    }
}
