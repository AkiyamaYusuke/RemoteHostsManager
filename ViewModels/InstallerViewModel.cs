using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace RemoteHosts
{
    internal sealed class InstallerViewModel : ObservableObject
    {
        private readonly IInstaller _installer;
        private readonly IEngine _engine;
        private readonly IDialogService _dialogs;
        private readonly Settings _settings;

        private string _installDir;
        private bool _createStartMenu = true;
        private bool _createDesktop;
        private bool _runAfterInstall = true;
        private double _progress;
        private string _status;
        private bool _isInstalling;

        public event EventHandler Installed;

        public InstallerViewModel(IInstaller installer, IEngine engine, IDialogService dialogs, Settings settings)
        {
            _installer = installer;
            _engine = engine;
            _dialogs = dialogs;
            _settings = settings;

            _installDir = installer.IsInstalled ? installer.InstalledDir : installer.DefaultDir;
            _status = installer.IsInstalled
                ? "已安装；点击「更新」覆盖安装目录中的版本。"
                : "选择安装位置后点击「安装」。";

            Title = installer.IsInstalled ? "更新 Remote Hosts Manager" : "安装 Remote Hosts Manager";
            ButtonText = installer.IsInstalled ? "更新" : "安装";

            InstallCommand = new RelayCommand(delegate { DoInstall(); },
                                              delegate { return !IsInstalling; });
        }

        public string Title { get; private set; }
        public string ButtonText { get; private set; }
        public ICommand InstallCommand { get; private set; }

        public string InstallDir
        {
            get { return _installDir; }
            set { Set(ref _installDir, value); }
        }

        public bool CreateStartMenu
        {
            get { return _createStartMenu; }
            set { Set(ref _createStartMenu, value); }
        }

        public bool CreateDesktop
        {
            get { return _createDesktop; }
            set { Set(ref _createDesktop, value); }
        }

        public bool RunAfterInstall
        {
            get { return _runAfterInstall; }
            set { Set(ref _runAfterInstall, value); }
        }

        public double Progress
        {
            get { return _progress; }
            private set { Set(ref _progress, value); }
        }

        public string Status
        {
            get { return _status; }
            private set { Set(ref _status, value); }
        }

        public bool IsInstalling
        {
            get { return _isInstalling; }
            private set
            {
                if (!Set(ref _isInstalling, value)) return;
                Raise("CanCancel");
                ((RelayCommand)InstallCommand).RaiseCanExecuteChanged();
            }
        }

        public bool CanCancel { get { return !_isInstalling; } }

        private async void DoInstall()
        {
            if (string.IsNullOrWhiteSpace(InstallDir))
            {
                _dialogs.ShowError("请选择安装目录。");
                return;
            }

            IsInstalling = true;
            Progress = 0;
            Status = "准备安装…";

            string dir = InstallDir;
            try
            {
                await Task.Run(delegate
                {
                    _installer.Install(dir, CreateStartMenu, CreateDesktop,
                        delegate(int p, string s)
                        {
                            Application.Current.Dispatcher.Invoke(new Action(delegate
                            {
                                Progress = p;
                                Status = s;
                            }));
                        });
                });

                Progress = 95;
                Status = "注册计划任务…";

                string exe = _installer.InstalledExe;
                string args = " -ExePath \"" + exe + "\""
                            + " -IntervalHours " + _settings.IntervalHours
                            + " -Boot " + (_settings.Boot ? 1 : 0)
                            + " -Logon " + (_settings.Logon ? 1 : 0)
                            + " -Network " + (_settings.Network ? 1 : 0);
                int code = _engine.RegisterTask(args);

                Progress = 100;
                IsInstalling = false;

                if (RunAfterInstall)
                {
                    Status = "安装完成，正在启动…";
                    try
                    {
                        // 安装程序本身是提权进程；通过 explorer 启动安装副本，
                        // 让它以普通权限运行（F1 等全局快捷键才不会被 UIPI 拦截）
                        ProcessStartInfo psi = new ProcessStartInfo("explorer.exe", "\"" + exe + "\"");
                        psi.UseShellExecute = false;
                        Process.Start(psi);
                    }
                    catch (Exception ex)
                    {
                        _dialogs.ShowError("安装完成，但启动失败：\r\n" + ex.Message);
                    }
                }
                else
                {
                    Status = "安装完成";
                    _dialogs.ShowMessage(
                        "安装完成：\r\n" + exe + "\r\n\r\n" +
                        (code == 0
                            ? "计划任务已指向安装位置，开机 / 登录 / 网络变化时会自动运行。"
                            : "计划任务注册失败，请以管理员身份重新运行安装程序。") +
                        "\r\n\r\n点击确定后退出安装程序。");
                }

                EventHandler handler = Installed;
                if (handler != null) handler(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                IsInstalling = false;
                Progress = 0;
                Status = "安装失败";
                _dialogs.ShowError("安装失败：\r\n" + ex.Message);
            }
        }
    }
}
