using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Input;

namespace RemoteHosts
{
    internal sealed class SettingsViewModel : ObservableObject
    {
        private readonly Settings _settings;
        private readonly IEngine _engine;
        private readonly IDialogService _dialogs;
        private readonly string _taskExePath;

        private IntervalOption _selectedInterval;
        private bool _boot;
        private bool _logon;
        private bool _network;
        private string _theme;

        private string _taskStatusText = "";
        private bool _taskExists;
        private bool _isTaskDisabled = true;
        private string _lastState = "";

        public SettingsViewModel(Settings s, IEngine engine, IDialogService dialogs, string taskExePath)
        {
            _settings = s;
            _engine = engine;
            _dialogs = dialogs;
            _taskExePath = taskExePath;

            IntervalOptions = new List<IntervalOption>
            {
                new IntervalOption { Hours = 0, Text = "关闭定时" },
                new IntervalOption { Hours = 1, Text = "每 1 小时" },
                new IntervalOption { Hours = 2, Text = "每 2 小时" },
                new IntervalOption { Hours = 4, Text = "每 4 小时" },
                new IntervalOption { Hours = 6, Text = "每 6 小时" },
                new IntervalOption { Hours = 12, Text = "每 12 小时" },
                new IntervalOption { Hours = 24, Text = "每 24 小时" }
            };

            _selectedInterval = IntervalOptions.FirstOrDefault(x => x.Hours == s.IntervalHours) ?? IntervalOptions[2];
            _boot = s.Boot;
            _logon = s.Logon;
            _network = s.Network;
            _theme = ThemeManager.Normalize(s.Theme);

            RepairTaskCommand = new RelayCommand(delegate { RepairTask(); });
            ToggleTaskCommand = new RelayCommand(delegate { ToggleTask(); });
            OpenHostsCommand = new RelayCommand(delegate { OpenHosts(); });
            UpdateHostsCommand = new RelayCommand(delegate { UpdateHosts(); });

            RefreshTaskStatus();
        }

        public List<IntervalOption> IntervalOptions { get; private set; }
        public ICommand RepairTaskCommand { get; private set; }
        public ICommand ToggleTaskCommand { get; private set; }
        public ICommand OpenHostsCommand { get; private set; }
        public ICommand UpdateHostsCommand { get; private set; }

        public IntervalOption SelectedInterval
        {
            get { return _selectedInterval; }
            // 窗口关闭时 ComboBox 可能把 SelectedItem 推成 null；忽略它，
            // 否则 IntervalHours 会变成 0，导致误判为“计划任务设置已修改”并弹 UAC。
            set { if (value != null) Set(ref _selectedInterval, value); }
        }

        public bool Boot { get { return _boot; } set { Set(ref _boot, value); } }
        public bool Logon { get { return _logon; } set { Set(ref _logon, value); } }
        public bool Network { get { return _network; } set { Set(ref _network, value); } }

        public int IntervalHours { get { return SelectedInterval == null ? 0 : SelectedInterval.Hours; } }

        public string TaskStatusText
        {
            get { return _taskStatusText; }
            private set { Set(ref _taskStatusText, value); }
        }

        public bool IsTaskDisabled
        {
            get { return _isTaskDisabled; }
            private set { Set(ref _isTaskDisabled, value); }
        }

        public bool IsThemeLight
        {
            get { return _theme == "light"; }
            set { if (value) SetTheme("light"); }
        }

        public bool IsThemeDark
        {
            get { return _theme == "dark"; }
            set { if (value) SetTheme("dark"); }
        }

        public bool IsThemeSystem
        {
            get { return _theme == "system"; }
            set { if (value) SetTheme("system"); }
        }

        public bool HasAnyTrigger()
        {
            return Boot || Logon || Network || IntervalHours > 0;
        }

        public void ApplyTo(Settings s)
        {
            s.IntervalHours = IntervalHours;
            s.Boot = Boot;
            s.Logon = Logon;
            s.Network = Network;
            s.Theme = _theme;
        }

        private void SetTheme(string key)
        {
            if (_theme == key) return;
            _theme = key;
            ThemeManager.Apply(key);
            Raise("IsThemeLight");
            Raise("IsThemeDark");
            Raise("IsThemeSystem");
        }

        private void RefreshTaskStatus()
        {
            Dictionary<string, string> kv = ParseKv(_engine.TaskStatus());
            _taskExists = Get(kv, "EXISTS") == "1";
            _lastState = Get(kv, "STATE");
            IsTaskDisabled = !_taskExists ||
                string.Equals(_lastState, "Disabled", StringComparison.OrdinalIgnoreCase);

            string text;
            if (!_taskExists)
            {
                text = "不存在";
            }
            else
            {
                text = IsTaskDisabled ? "已暂停" : StateText(_lastState);
                int iv = ParseInterval(Get(kv, "INTERVAL"));
                if (iv > 0) text += " · 每 " + iv + " 小时";
            }
            TaskStatusText = text;
        }

        private void RepairTask()
        {
            if (!HasAnyTrigger())
            {
                _dialogs.ShowError("至少保留一个触发条件。");
                return;
            }

            int code = PrivilegedOperations.RegisterTask(
                _taskExePath, IntervalHours, Boot, Logon, Network);
            RefreshTaskStatus();
            if (code == 0)
                _dialogs.ShowMessage("计划任务已重建。");
            else if (code == -1)
                _dialogs.ShowError("已取消：重建计划任务需要管理员权限。");
            else
                _dialogs.ShowMessage("重建失败，请查看日志。");
        }

        private void ToggleTask()
        {
            if (!_taskExists ||
                (!string.Equals(_lastState, "Ready", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(_lastState, "Disabled", StringComparison.OrdinalIgnoreCase)))
            {
                RepairTask();
                return;
            }

            int code = PrivilegedOperations.SetTaskEnabled(IsTaskDisabled);
            if (code == 0) RefreshTaskStatus();
            else if (code == -1) _dialogs.ShowError("已取消：切换计划任务需要管理员权限。");
            else _dialogs.ShowError("切换失败，请查看日志。");
        }

        private void OpenHosts()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("notepad.exe", "\"" + AppPaths.HostsPath + "\"");
                if (!PrivilegedOperations.IsAdmin)
                {
                    // 标准用户直接打开（提权）notepad，否则保存 hosts 会失败
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                }
                Process.Start(psi);
            }
            catch (Exception ex) { _dialogs.ShowError("打开失败（需要管理员权限）：\r\n" + ex.Message); }
        }

        private void UpdateHosts()
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                int code = PrivilegedOperations.UpdateHosts();
                if (code == -1)
                {
                    _dialogs.ShowError("已取消：更新 hosts 需要管理员权限。");
                    return;
                }

                string tail = Tail(AppPaths.LogPath, 4);
                _dialogs.ShowMessage(
                    (code == 0 ? "hosts 更新完成。\r\n\r\n" : "hosts 更新失败（退出码 " + code + "）。\r\n\r\n") + tail);
            }
            catch (Exception ex)
            {
                _dialogs.ShowError("更新失败：\r\n" + ex.Message);
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }
        }

        private static string Tail(string path, int lines)
        {
            try
            {
                if (!File.Exists(path)) return "";
                string[] all = File.ReadAllLines(path);
                int start = Math.Max(0, all.Length - lines);
                return string.Join("\r\n", all, start, all.Length - start);
            }
            catch { return ""; }
        }

        private static string StateText(string state)
        {
            switch ((state ?? "").ToLowerInvariant())
            {
                case "ready": return "就绪";
                case "running": return "运行中";
                case "queued": return "排队中";
                case "disabled": return "已暂停";
                default: return state;
            }
        }

        private static int ParseInterval(string v)
        {
            if (string.IsNullOrEmpty(v)) return 0;
            v = v.Trim().ToUpperInvariant();
            if (!v.StartsWith("PT")) return 0;
            v = v.Substring(2);
            if (v.EndsWith("H"))
            {
                int h;
                if (int.TryParse(v.Substring(0, v.Length - 1), out h)) return h;
            }
            return 0;
        }

        private static Dictionary<string, string> ParseKv(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return d;
            foreach (string line in text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = line.IndexOf('=');
                if (i <= 0) continue;
                d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }
            return d;
        }

        private static string Get(Dictionary<string, string> d, string key)
        {
            string v;
            return d.TryGetValue(key, out v) ? v : "";
        }
    }
}
