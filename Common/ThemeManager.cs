using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace RemoteHosts
{
    // 亮色 / 暗色 / 跟随系统：运行时替换主题字典，样式统一用 DynamicResource
    internal static class ThemeManager
    {
        public static event Action ThemeChanged;

        private const int WM_SETTINGCHANGE = 0x001A;

        private static string _mode = "system";
        private static bool _appliedDark;
        private static HwndSource _watcher;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static string CurrentMode { get { return _mode; } }
        public static bool IsDark { get { return _appliedDark; } }

        public static void Apply(string mode)
        {
            _mode = Normalize(mode);
            bool dark = ResolveDark(_mode);
            _appliedDark = dark;

            if (Application.Current != null)
            {
                var dicts = Application.Current.Resources.MergedDictionaries;
                var theme = new ResourceDictionary();
                theme.Source = new Uri(
                    dark ? "pack://application:,,,/Themes/Dark.xaml" : "pack://application:,,,/Themes/Light.xaml",
                    UriKind.Absolute);

                int index = -1;
                for (int i = 0; i < dicts.Count; i++)
                {
                    Uri src = dicts[i].Source;
                    string s = src == null ? "" : src.OriginalString;
                    if (s.EndsWith("Themes/Light.xaml", StringComparison.OrdinalIgnoreCase) ||
                        s.EndsWith("Themes/Dark.xaml", StringComparison.OrdinalIgnoreCase))
                    {
                        index = i;
                        break;
                    }
                }

                if (index >= 0) dicts[index] = theme;
                else dicts.Insert(0, theme);

                foreach (Window w in Application.Current.Windows) ApplyWindowChrome(w);
                EnsureWatcher();
            }

            Action handler = ThemeChanged;
            if (handler != null) handler();
        }

        // 让 Windows 11 的标题栏跟随暗色主题（Win10 不支持时静默忽略）
        public static void ApplyWindowChrome(Window window)
        {
            if (window == null) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = _appliedDark ? 1 : 0;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
                int corner = 2;                                          // DWMWA_WINDOW_CORNER_PREFERENCE (round)
                DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
            }
            catch { }
        }

        public static string Normalize(string mode)
        {
            string m = (mode ?? "").Trim().ToLowerInvariant();
            if (m == "light" || m == "dark") return m;
            return "system";
        }

        private static bool ResolveDark(string mode)
        {
            if (mode == "dark") return true;
            if (mode == "light") return false;
            return IsSystemDark();
        }

        private static bool IsSystemDark()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    if (v is int) return (int)v == 0;
                }
            }
            catch { }
            return false;
        }

        // “跟随系统”时监听 WM_SETTINGCHANGE（lParam = ImmersiveColorSet），系统切换主题后自动重应用
        private static void EnsureWatcher()
        {
            if (_watcher != null) return;
            if (Application.Current == null) return;

            // 隐藏的顶层窗口：WM_SETTINGCHANGE 是广播消息，只有顶层窗口能收到
            var parameters = new HwndSourceParameters("RemoteHostsThemeWatcher")
            {
                WindowStyle = 0,
                Width = 0,
                Height = 0
            };
            _watcher = new HwndSource(parameters);
            _watcher.AddHook(OnSettingChange);
        }

        private static IntPtr OnSettingChange(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_SETTINGCHANGE) return IntPtr.Zero;

            string area = lParam == IntPtr.Zero ? null : Marshal.PtrToStringAuto(lParam);
            if (area != null &&
                area != "ImmersiveColorSet" &&
                area != "Personalize")
                return IntPtr.Zero;

            if (_mode == "system" && IsSystemDark() != _appliedDark)
                Apply("system");
            return IntPtr.Zero;
        }
    }
}
