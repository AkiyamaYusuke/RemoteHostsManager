using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace RemoteHosts
{
    // Windows 本机安装：复制 exe、公共快捷方式、卸载注册项
    internal sealed class WindowsInstaller : IInstaller
    {
        private const string ExeName = "RemoteHostsManager.exe";
        private const string ShortcutName = "Remote Hosts Manager.lnk";
        private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\RemoteHostsManager";

        public string CurrentExe { get { return Path.GetFullPath(AppPaths.ExePath); } }

        public string DefaultDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "RemoteHostsManager");
            }
        }

        public string InstalledDir
        {
            get
            {
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(UninstallKey))
                    {
                        string v = k == null ? null : k.GetValue("InstallLocation") as string;
                        if (!string.IsNullOrWhiteSpace(v)) return Path.GetFullPath(v.Trim());
                    }
                }
                catch { }
                return DefaultDir;
            }
        }

        public string InstalledExe { get { return Path.Combine(InstalledDir, ExeName); } }

        public bool IsInstalled
        {
            get
            {
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(UninstallKey))
                    {
                        if (k == null) return false;
                    }
                }
                catch { return false; }
                return File.Exists(InstalledExe);
            }
        }

        public bool IsRunningInstalled { get { return SamePath(CurrentExe, InstalledExe); } }

        private static string StartMenuLnk
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    "Programs", ShortcutName);
            }
        }

        private static string StartMenuUninstallLnk
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                    "Programs", "卸载 Remote Hosts Manager.lnk");
            }
        }

        private static string DesktopLnk
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                    ShortcutName);
            }
        }

        public void Install(string targetDir, bool startMenu, bool desktop, Action<int, string> progress)
        {
            Report(progress, 5, "准备安装…");
            if (string.IsNullOrWhiteSpace(targetDir)) throw new ArgumentException("安装目录不能为空。");

            string dir = Path.GetFullPath(targetDir.Trim());
            string root = Path.GetPathRoot(dir) ?? "";
            if (string.Equals(dir.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("不要直接安装到盘符根目录，请使用子目录，例如 D:\\Programs\\RemoteHostsManager。");

            // 记录旧安装位置（写注册表之前）
            string previousDir = InstalledDir;
            string previousExe = InstalledExe;
            bool hadPrevious = IsInstalled && !SamePath(previousDir, dir);

            string target = Path.Combine(dir, ExeName);
            if (!SamePath(target, CurrentExe))
            {
                // 不允许把“安装”变成在 dist 里再生成一个固定名副本
                if (SamePath(dir, Path.GetDirectoryName(CurrentExe)))
                    throw new ArgumentException("安装目录不能是当前 exe 所在目录，请选择其他目录。");

                Report(progress, 15, "创建安装目录…");
                Directory.CreateDirectory(dir);
                Report(progress, 30, "复制程序文件…");
                StopProcessesAt(target);
                CopyWithRetry(CurrentExe, target);
                Report(progress, 60, "程序文件已复制…");
            }

            Report(progress, 70, "创建快捷方式…");
            if (startMenu)
            {
                CreateShortcut(StartMenuLnk, target, dir);
                CreateShortcut(StartMenuUninstallLnk, target, dir, "--uninstall");
            }
            else
            {
                TryDelete(StartMenuLnk);
                TryDelete(StartMenuUninstallLnk);
            }

            if (desktop) CreateShortcut(DesktopLnk, target, dir);
            else TryDelete(DesktopLnk);

            Report(progress, 85, "写入卸载信息…");
            WriteUninstallEntry(dir, target);

            // 换目录安装：新位置成功后就清理旧安装（exe 和 logs；其他文件不动）
            if (hadPrevious)
            {
                Report(progress, 92, "清理旧安装…");
                if (!SamePath(previousExe, CurrentExe)) StopProcessesAt(previousExe);
                TryDelete(previousExe);
                TryDeleteTree(Path.Combine(previousDir, "logs"));
                TryDeleteEmptyDir(previousDir);
            }

            Report(progress, 95, "安装文件完成…");
        }

        public void Uninstall()
        {
            string exe = InstalledExe;
            string dir = Path.GetDirectoryName(exe);
            bool self = SamePath(exe, CurrentExe);

            TryDelete(StartMenuLnk);
            TryDelete(StartMenuUninstallLnk);
            TryDelete(DesktopLnk);
            DeleteUninstallEntry();

            if (self)
            {
                // 当前运行的就是安装副本：等进程退出后由后台脚本删除
                ScheduleDeleteAfterExit(exe, dir);
            }
            else
            {
                StopProcessesAt(exe);
                TryDelete(exe);
                TryDeleteEmptyDir(dir);
            }
        }

        public void UninstallForExit()
        {
            string exe = InstalledExe;
            string dir = Path.GetDirectoryName(exe);
            bool self = SamePath(exe, CurrentExe);

            TryDelete(StartMenuLnk);
            TryDelete(StartMenuUninstallLnk);
            TryDelete(DesktopLnk);
            DeleteUninstallEntry();

            if (self)
            {
                // 进程退出后由后台脚本删除自身和空的安装目录
                ScheduleDeleteAfterExit(exe, dir);
            }
            else
            {
                StopProcessesAt(exe);
                TryDelete(exe);
                TryDeleteEmptyDir(dir);
            }
        }

        // 启动一个隐藏的 PowerShell 等待当前进程退出，然后删除 exe（及空的安装目录）
        private static void ScheduleDeleteAfterExit(string exe, string dir)
        {
            try
            {
                string script = Path.Combine(Path.GetTempPath(),
                    "rhm_uninstall_" + Guid.NewGuid().ToString("N") + ".ps1");

                string body =
                    "param([int]$TargetPid,[string]$Exe,[string]$Dir)\r\n" +
                    "try { Wait-Process -Id $TargetPid -ErrorAction SilentlyContinue } catch { }\r\n" +
                    "for ($i=0; $i -lt 40; $i++) {\r\n" +
                    "  try { Remove-Item -LiteralPath $Exe -Force -ErrorAction Stop; break }\r\n" +
                    "  catch { Start-Sleep -Milliseconds 500 }\r\n" +
                    "}\r\n" +
                    "try { Remove-Item -LiteralPath (Join-Path $Dir 'logs') -Recurse -Force -ErrorAction SilentlyContinue } catch { }\r\n" +
                    "try { Remove-Item -LiteralPath $Dir -Force -ErrorAction SilentlyContinue } catch { }\r\n" +
                    "Remove-Item -LiteralPath $PSCommandPath -Force -ErrorAction SilentlyContinue\r\n";
                File.WriteAllText(script, body, new System.Text.UTF8Encoding(false));

                int pid = Process.GetCurrentProcess().Id;
                string args = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script +
                              "\" " + pid + " \"" + exe + "\" \"" + dir + "\"";
                Process.Start(new ProcessStartInfo("powershell.exe", args)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    WindowStyle = ProcessWindowStyle.Hidden
                });
            }
            catch { }
        }

        private static void Report(Action<int, string> progress, int value, string text)
        {
            if (progress == null) return;
            try { progress(value, text); } catch { }
        }

        private static void CreateShortcut(string lnkPath, string target, string workingDir, string arguments = null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lnkPath));
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;

                dynamic shell = Activator.CreateInstance(shellType);
                dynamic lnk = shell.CreateShortcut(lnkPath);
                lnk.TargetPath = target;
                lnk.WorkingDirectory = workingDir;
                lnk.IconLocation = target + ",0";
                lnk.Description = "Remote Hosts Manager";
                if (!string.IsNullOrEmpty(arguments)) lnk.Arguments = arguments;
                lnk.Save();
            }
            catch { }
        }

        private static void WriteUninstallEntry(string dir, string exe)
        {
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(UninstallKey, true))
            {
                if (k == null) return;
                k.SetValue("DisplayName", "Remote Hosts Manager");
                k.SetValue("DisplayVersion", InfoVersion());
                k.SetValue("Publisher", "Remote Hosts Manager");
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("InstallLocation", dir);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("UninstallString", "\"" + exe + "\" --uninstall");
                k.SetValue("SystemComponent", 0, RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                try
                {
                    k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
                }
                catch { }
            }
        }

        private static void DeleteUninstallEntry()
        {
            try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false); }
            catch { }
        }

        private static string InfoVersion()
        {
            try
            {
                AssemblyInformationalVersionAttribute a =
                    (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                        Assembly.GetExecutingAssembly(), typeof(AssemblyInformationalVersionAttribute));
                if (a != null && !string.IsNullOrEmpty(a.InformationalVersion)) return a.InformationalVersion;
            }
            catch { }
            return "1.0.0";
        }

        private static void CopyWithRetry(string source, string target)
        {
            Exception last = null;
            for (int i = 0; i < 6; i++)
            {
                try { File.Copy(source, target, true); return; }
                catch (Exception ex) { last = ex; Thread.Sleep(500); }
            }
            throw new IOException("无法写入安装目录（文件可能正在运行）：" + target, last);
        }

        // 结束占用目标 exe 的旧进程（不动当前进程）
        private void StopProcessesAt(string exePath)
        {
            string name = Path.GetFileNameWithoutExtension(exePath);
            foreach (Process p in Process.GetProcessesByName(name))
            {
                try
                {
                    string path = p.MainModule.FileName;
                    if (SamePath(path, exePath) && !SamePath(path, CurrentExe))
                    {
                        p.Kill();
                        p.WaitForExit(5000);
                    }
                }
                catch { }
            }
            Thread.Sleep(300);
        }

        private static bool SamePath(string a, string b)
        {
            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        private static void TryDeleteEmptyDir(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, false); } catch { }
        }

        private static void TryDeleteTree(string dir)
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        }
    }
}
