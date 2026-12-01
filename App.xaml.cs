using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;


namespace RemoteHosts
{
    public partial class App : Application
    {
        // 测试/便携运行时可加 --no-task，避免启动时改写计划任务
        internal static bool SuppressTaskEnsure;
        // light（便携构建）始终跳过安装器，双击直接进主界面
        internal static bool ForcePortable = false;

        public App()
        {
            // 兜底：未处理异常写日志并提示，避免无声崩溃
            DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
            {
                try { NativeEngine.Log("未处理异常：" + e.Exception); } catch { }
                ShowThemedMessage("程序发生错误：\n" + e.Exception.Message, MessageDialogKind.Error);
                e.Handled = false;
            };
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            SuppressTaskEnsure = Array.Exists(e.Args, a => string.Equals(a, "--no-task", StringComparison.OrdinalIgnoreCase));

#if LIGHT
            ForcePortable = true;
#endif

            // 提权子进程：执行一次性特权操作后退出（无窗口）
            int elevatedIndex = Array.IndexOf(e.Args, "--elevated");
            if (elevatedIndex >= 0 && elevatedIndex + 1 < e.Args.Length)
            {
                int opCode = RunElevatedOperation(e.Args, elevatedIndex + 1);
                Shutdown(opCode);
                return;
            }

#if !LIGHT
            // 卸载模式（“应用和功能”调用）：删除任务、快捷方式、注册项与安装副本
            if (Array.Exists(e.Args, a => string.Equals(a, "--uninstall", StringComparison.OrdinalIgnoreCase)))
            {
                if (!PrivilegedOperations.IsAdmin)
                {
                    int elevatedCode = PrivilegedOperations.RunElevated("--uninstall");
                    Shutdown(elevatedCode);
                    return;
                }

                int code = 0;
                try
                {
                    NativeEngine.UnregisterTask();
                    new WindowsInstaller().UninstallForExit();
                    ShowThemedMessage(
                        "Remote Hosts Manager 已卸载。\r\n\r\n程序文件会在退出后自动删除；" +
                        "设备数据与设置保留在 %LOCALAPPDATA%\\RemoteHostsManager。",
                        MessageDialogKind.Info);
                }
                catch (Exception ex)
                {
                    code = 1;
                    ShowThemedMessage("卸载失败：\r\n" + ex.Message, MessageDialogKind.Error);
                }
                Shutdown(code);
                return;
            }
#endif

            // 计划任务模式：只更新 hosts，不创建窗口
            if (Array.Exists(e.Args, a => string.Equals(a, "--task", StringComparison.OrdinalIgnoreCase)))
            {
                int code;
                try { code = NativeEngine.Update(); }
                catch { code = 1; }
                Shutdown(code);
                return;
            }

            // 启动时应用主题（light / dark / system）
            Settings settings;
            try { settings = Settings.Load(); }
            catch { settings = new Settings(); }
            ThemeManager.Apply(settings.Theme);

            base.OnStartup(e);

            // 未安装（或从 dist 运行）时先进入安装界面；安装副本直接启动主程序。
            // --portable 可跳过安装，直接运行当前 exe（开发/测试用）。
            WindowsInstaller installer = new WindowsInstaller();
            bool portable = ForcePortable ||
                Array.Exists(e.Args, a => string.Equals(a, "--portable", StringComparison.OrdinalIgnoreCase));

            if (!portable && !installer.IsRunningInstalled)
            {
#if !LIGHT
                // 安装/更新需要写 Program Files 和计划任务：由安装界面以管理员身份运行
                if (!PrivilegedOperations.IsAdmin)
                {
                    bool started = PrivilegedOperations.StartElevated("--installer");
                    if (!started)
                    {
                        ShowThemedMessage("安装需要管理员权限，已取消。", MessageDialogKind.Info);
                    }
                    Shutdown(started ? 0 : 1);
                    return;
                }
#endif
                InstallWindow w = new InstallWindow();
                w.DataContext = new InstallerViewModel(
                    installer, new NativeEngineService(), new WpfDialogService(w), settings);
                Application.Current.MainWindow = w;
                w.Show();
            }
            else
            {
                Window w = new MainWindow();
                Application.Current.MainWindow = w;
                w.Show();
            }
        }

        // 统一使用项目内主题化对话框；只有它自身加载失败时才退回系统 MessageBox
        private static void ShowThemedMessage(string message, MessageDialogKind kind)
        {
            try
            {
                Window owner = Application.Current == null ? null : Application.Current.MainWindow;
                MessageDialogWindow.Show(owner, message, "Remote Hosts Manager", kind, false);
            }
            catch
            {
                try
                {
                    MessageBox.Show(message, "Remote Hosts Manager", MessageBoxButton.OK,
                        kind == MessageDialogKind.Error ? MessageBoxImage.Error : MessageBoxImage.Information);
                }
                catch { }
            }
        }

        private static int RunElevatedOperation(string[] args, int index)
        {
            try
            {
                string op = args[index];
                switch (op)
                {
                    case "update":
                        return NativeEngine.Update();

                    case "register":
                    {
                        string exe = args[index + 1];
                        int interval = int.Parse(args[index + 2]);
                        bool boot = args[index + 3] == "1";
                        bool logon = args[index + 4] == "1";
                        bool network = args[index + 5] == "1";
                        string taskArgs = PrivilegedOperations.BuildTaskArgs(exe, interval, boot, logon, network);
                        return NativeEngine.RegisterTask(taskArgs);
                    }

                    case "enable-task":
                        NativeEngine.SetTaskEnabled(args[index + 1] == "1");
                        return 0;

                    case "unregister-task":
                        return NativeEngine.UnregisterTask();

                    case "clear-log":
                        Directory.CreateDirectory(AppPaths.LogDir);
                        File.WriteAllText(AppPaths.LogPath, "");
                        return 0;

                    default:
                        return 1;
                }
            }
            catch (Exception ex)
            {
                try { NativeEngine.Log("提权操作失败：" + ex.Message); } catch { }
                return 1;
            }
        }
    }
}
