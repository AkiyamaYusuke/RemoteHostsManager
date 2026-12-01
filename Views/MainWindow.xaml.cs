using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace RemoteHosts
{
    public partial class MainWindow : Window
    {
        private readonly MainViewModel _vm;

        public MainWindow()
        {
            InitializeComponent();

            _vm = new MainViewModel(new NativeEngineService(), new WpfDialogService(this));
            DataContext = _vm;

            // 设备/用户变化后按内容重新计算列宽；用户手动拖过列宽后不再自动改
            _vm.LayoutChanged += delegate
            {
                _columnsManuallyResized = false;
                Dispatcher.BeginInvoke(new Action(AutoFitColumns), DispatcherPriority.Background);
            };

            // 设备清单出现时给它一个可拖动的初始高度；隐藏时收回
            _vm.PropertyChanged += delegate(object sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == "HasInventory" && InventoryRow != null)
                    InventoryRow.Height = _vm.HasInventory ? new GridLength(240) : new GridLength(0);
            };

            Loaded += MainWindow_Loaded;
            SourceInitialized += MainWindow_SourceInitialized;
            SizeChanged += delegate
            {
                ClampLogHeight();
                if (!_columnsManuallyResized)
                    Dispatcher.BeginInvoke(new Action(AutoFitColumns), DispatcherPriority.Background);
            };
        }

        // WindowChrome + WindowStyle=None：最大化时限制在显示器工作区，避免盖住任务栏/左右裁切
        private const int WM_GETMINMAXINFO = 0x0024;
        private const int MONITOR_DEFAULTTONEAREST = 2;
        private const uint ABM_GETSTATE = 0x4;
        private const int ABS_AUTOHIDE = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT Reserved;
            public POINT MaxSize;
            public POINT MaxPosition;
            public POINT MinTrackSize;
            public POINT MaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        [DllImport("shell32.dll")]
        private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        private void MainWindow_SourceInitialized(object sender, EventArgs e)
        {
            ThemeManager.ApplyWindowChrome(this);
            IntPtr handle = new WindowInteropHelper(this).Handle;
            HwndSource source = HwndSource.FromHwnd(handle);
            if (source != null) source.AddHook(WndProc);
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_GETMINMAXINFO)
            {
                ApplyWorkArea(hwnd, lParam);
                handled = true;
            }
            return IntPtr.Zero;
        }

        private static void ApplyWorkArea(IntPtr hwnd, IntPtr lParam)
        {
            try
            {
                MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (monitor == IntPtr.Zero) return;

                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (!GetMonitorInfo(monitor, ref mi)) return;

                RECT work = mi.rcWork;
                RECT mon = mi.rcMonitor;

                int width = work.Right - work.Left;
                int height = work.Bottom - work.Top;

                // 自动隐藏的任务栏需要底部留出触发区，否则最大化窗口会挡住它
                try
                {
                    APPBARDATA abd = new APPBARDATA();
                    abd.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
                    UIntPtr state = SHAppBarMessage(ABM_GETSTATE, ref abd);
                    if (((int)state.ToUInt64() & ABS_AUTOHIDE) != 0) height -= 2;
                }
                catch { }

                mmi.MaxPosition.X = work.Left - mon.Left;
                mmi.MaxPosition.Y = work.Top - mon.Top;
                mmi.MaxSize.X = width;
                mmi.MaxSize.Y = height;
                mmi.MaxTrackSize = mmi.MaxSize;

                Marshal.StructureToPtr(mmi, lParam, true);
            }
            catch { }
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                _vm.Initialize();
            }
            catch (Exception ex)
            {
                MessageDialogWindow.Show(this, "初始化失败：" + ex.Message,
                    "Remote Hosts Manager", MessageDialogKind.Error, false);
            }
            ClampLogHeight();
            Dispatcher.BeginInvoke(new Action(AutoFitColumns), DispatcherPriority.Background);
        }

        private void Settings_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.SettingsCommand.CanExecute(null)) _vm.SettingsCommand.Execute(null);
        }

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void Maximize_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // 日志区域最大不超过窗口高度的 1/3，最小 90
        private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e)
        {
            ClampLogHeight();
        }

        private void ClampLogHeight()
        {
            double max = Math.Max(90, Math.Min(ActualHeight / 3.0, ActualHeight - 332));
            if (LogRow.ActualHeight > max)
                LogRow.Height = new GridLength(max);
            else if (LogRow.ActualHeight < 90)
                LogRow.Height = new GridLength(90);
        }

        // ------------------------------------------------------------
        // 表头列宽拖拽：Thumb 直接驱动共享列宽，表头与所有设备行同步
        // ------------------------------------------------------------
        private readonly Dictionary<string, double> _columnWidths = new Dictionary<string, double>();
        private bool _columnsManuallyResized;

        // 按内容计算列宽，然后把整张表精确铺满当前窗口：
        // 内容放不下时等比收缩（换行），有多余宽度时按内容比例分配，避免任何列留下大片空白。
        // 窗口尺寸本身不调整。
        private void AutoFitColumns()
        {
            try
            {
            if (_vm == null || _vm.Devices.Count == 0 || _columnsManuallyResized) return;

            double viewport = DeviceScrollViewer.ActualWidth;
            if (viewport < 100) viewport = Math.Max(600, ActualWidth - 60);
            viewport -= 24;

            double wDevice = MeasureText("设备", 13);
            double wUser = MeasureText("SSH 用户", 13);
            double wHost = MeasureText("Host 名称", 13);
            double wStatus = MeasureText("SSH 状态", 13);
            double wAlias = MeasureText("别名（hosts）", 13);
            double wHostname = MeasureText("主机名 / FQDN", 13);
            double wIp = MeasureText("IP", 13);
            double wDetail = 0;

            foreach (DeviceViewModel d in _vm.Devices)
            {
                wDevice = Math.Max(wDevice, MeasureText(d.Name, 13));
                wHostname = Math.Max(wHostname, MeasureText(d.Hostname, 13));
                wAlias = Math.Max(wAlias, MeasureText(d.ExtraText, 13));
                wIp = Math.Max(wIp, MeasureText(d.LastIp, 13));
                foreach (string line in (d.DetailText ?? "").Split('\n'))
                    wDetail = Math.Max(wDetail, MeasureText(line.TrimEnd('\r'), 12));

                foreach (SshAccountViewModel a in d.Users)
                {
                    wUser = Math.Max(wUser, MeasureText(a.User, 13));
                    wHost = Math.Max(wHost, MeasureText(a.Alias, 13));
                    wStatus = Math.Max(wStatus, MeasureText(a.AuthText, 13));
                }
            }

            // 别名和 IP 保持内容宽度；其余列在窗口内伸缩
            double alias = Math.Max(80, wAlias + 44);
            double ip = Math.Max(122, wIp + 32);
            double[] desired = {
                Math.Max(160, wDevice + 58),
                Math.Max(80, wUser + 32),
                Math.Max(110, wHost + 40),
                Math.Max(85, wStatus + 32),
                Math.Max(130, wHostname + 36),
                Math.Max(200, wDetail + 28)
            };

            double available = viewport - alias - ip;
            double sum = 0;
            foreach (double w in desired) sum += w;

            if (available < 300) available = 300;

            if (sum > available)
            {
                // 内容比窗口宽：等比收缩，文字换行而不是出现横向滚动
                double scale = available / sum;
                for (int i = 0; i < desired.Length; i++)
                    desired[i] = Math.Max(60, desired[i] * scale);
                sum = 0;
                foreach (double w in desired) sum += w;

                if (sum > available)
                {
                    double fit = available / sum;
                    for (int i = 0; i < desired.Length; i++)
                        desired[i] = Math.Max(40, desired[i] * fit);
                    sum = 0;
                    foreach (double w in desired) sum += w;
                }
            }
            else if (sum > 0)
            {
                // 有多余宽度：按内容比例分配，不留空白
                double extra = available - sum;
                for (int i = 0; i < desired.Length; i++)
                    desired[i] += extra * desired[i] / sum;
                sum = available;
            }

            double device = Math.Round(desired[0]);
            double user = Math.Round(desired[1]);
            double host = Math.Round(desired[2]);
            double status = Math.Round(desired[3]);
            double hostname = Math.Round(desired[4]);
            double aliasR = Math.Round(alias);
            double ipR = Math.Round(ip);
            double detail = Math.Max(120, viewport - device - user - host - status - hostname - aliasR - ipR);

            SetColumnWidth("Device", new GridLength(device));
            SetColumnWidth("User", new GridLength(user));
            SetColumnWidth("Host", new GridLength(host));
            SetColumnWidth("Status", new GridLength(status));
            SetColumnWidth("Alias", new GridLength(aliasR));
            SetColumnWidth("Hostname", new GridLength(hostname));
            SetColumnWidth("Ip", new GridLength(ipR));
            SetColumnWidth("Detail", new GridLength(detail));
            }
            catch { }
        }

        private double MeasureText(string text, double fontSize)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            FormattedText ft = new FormattedText(text, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), fontSize,
                Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            return ft.WidthIncludingTrailingWhitespace;
        }

        // 横向滚动时表头跟随，保证列始终对齐
        private void DeviceScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (HeaderScroll == null) return;
            if (e.HorizontalChange != 0 || e.ExtentWidthChange != 0)
                HeaderScroll.ScrollToHorizontalOffset(e.HorizontalOffset);
        }

        private void ColumnThumb_DragStarted(object sender, DragStartedEventArgs e)
        {
            _columnsManuallyResized = true;
            Thumb thumb = sender as Thumb;
            if (thumb == null) return;
            string key = thumb.Tag as string;
            Grid grid = thumb.Parent as Grid;
            if (string.IsNullOrEmpty(key) || grid == null) return;

            int index = Grid.GetColumn(thumb);
            if (index < 0 || index >= grid.ColumnDefinitions.Count) return;

            // 起始列可能是星号宽度，先换算成当前像素，再按增量调整
            double width = grid.ColumnDefinitions[index].ActualWidth;
            _columnWidths[key] = width;
            SetColumnWidth(key, new GridLength(width));
        }

        private void ColumnThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            Thumb thumb = sender as Thumb;
            string key = thumb == null ? null : thumb.Tag as string;
            if (string.IsNullOrEmpty(key)) return;

            double width;
            if (!_columnWidths.TryGetValue(key, out width)) return;
            width = Math.Max(48, width + e.HorizontalChange);
            _columnWidths[key] = width;
            SetColumnWidth(key, new GridLength(width));
        }

        private void SetColumnWidth(string key, GridLength width)
        {
            TableColumns c = _vm.Columns;
            switch (key)
            {
                case "Device": c.Device = width; break;
                case "User": c.User = width; break;
                case "Host": c.Host = width; break;
                case "Status": c.Status = width; break;
                case "Alias": c.Alias = width; break;
                case "Hostname": c.Hostname = width; break;
                case "Ip": c.Ip = width; break;
                case "Detail": c.Detail = width; break;
            }
        }

        // 点设备块：选中该设备（默认选第一个用户）；双击编辑设备
        private void DeviceBlock_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)        {
            FrameworkElement element = sender as FrameworkElement;
            DeviceViewModel vm = element == null ? null : element.DataContext as DeviceViewModel;
            if (vm == null) return;

            _vm.SelectDevice(vm);
            if (e.ClickCount == 2) _vm.EditDevice(vm);
        }

        // 点用户行选中该用户；双击进入该用户的编辑
        private void UserRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            FrameworkElement element = sender as FrameworkElement;
            SshAccountViewModel vm = element == null ? null : element.DataContext as SshAccountViewModel;
            if (vm == null) return;

            _vm.SelectAccount(vm);
            if (e.ClickCount == 2) _vm.EditAccount(vm);
        }

        private static SshAccountViewModel AccountFromMenu(object sender)
        {
            MenuItem item = sender as MenuItem;
            if (item == null) return null;

            ContextMenu menu = item.Parent as ContextMenu;
            if (menu == null) menu = ItemsControl.ItemsControlFromItemContainer(item) as ContextMenu;
            FrameworkElement target = menu == null ? null : menu.PlacementTarget as FrameworkElement;
            return target == null ? null : target.DataContext as SshAccountViewModel;
        }

        private static DeviceViewModel DeviceFromMenu(object sender)
        {
            MenuItem item = sender as MenuItem;
            if (item == null) return null;

            ContextMenu menu = item.Parent as ContextMenu;
            if (menu == null) menu = ItemsControl.ItemsControlFromItemContainer(item) as ContextMenu;
            FrameworkElement target = menu == null ? null : menu.PlacementTarget as FrameworkElement;
            return target == null ? null : target.DataContext as DeviceViewModel;
        }

        private void EditDeviceMenu_Click(object sender, RoutedEventArgs e)
        {
            DeviceViewModel vm = DeviceFromMenu(sender);
            if (vm != null) _vm.EditDevice(vm);
        }

        private void DetailsDeviceMenu_Click(object sender, RoutedEventArgs e)
        {
            DeviceViewModel vm = DeviceFromMenu(sender);
            if (vm == null) return;
            _vm.SelectDevice(vm);
            if (_vm.DetailsCommand.CanExecute(null)) _vm.DetailsCommand.Execute(null);
        }

        private void AddAccountMenu_Click(object sender, RoutedEventArgs e)
        {
            DeviceViewModel vm = DeviceFromMenu(sender);
            if (vm != null) _vm.AddAccount(vm);
        }

        private void DeleteDeviceMenu_Click(object sender, RoutedEventArgs e)
        {
            DeviceViewModel vm = DeviceFromMenu(sender);
            if (vm == null) return;
            _vm.SelectDevice(vm);
            if (_vm.DeleteCommand.CanExecute(null)) _vm.DeleteCommand.Execute(null);
        }

        private void EditUserMenu_Click(object sender, RoutedEventArgs e)
        {
            SshAccountViewModel vm = AccountFromMenu(sender);
            if (vm == null) return;
            _vm.SelectAccount(vm);
            _vm.EditAccount(vm);
        }

        private void DetailsUserMenu_Click(object sender, RoutedEventArgs e)
        {
            SshAccountViewModel vm = AccountFromMenu(sender);
            if (vm == null) return;
            _vm.SelectAccount(vm);
            if (_vm.DetailsCommand.CanExecute(null)) _vm.DetailsCommand.Execute(null);
        }

        private void SshUserMenu_Click(object sender, RoutedEventArgs e)
        {
            SshAccountViewModel vm = AccountFromMenu(sender);
            if (vm == null) return;
            _vm.SelectAccount(vm);
            if (_vm.SshCommand.CanExecute(null)) _vm.SshCommand.Execute(null);
        }

        private void CopySshUserMenu_Click(object sender, RoutedEventArgs e)
        {
            SshAccountViewModel vm = AccountFromMenu(sender);
            if (vm == null) return;
            _vm.SelectAccount(vm);
            if (_vm.CopySshCommand.CanExecute(null)) _vm.CopySshCommand.Execute(null);
        }

        private void CopyPublicKeyMenu_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.CopyPublicKeyCommand.CanExecute(null)) _vm.CopyPublicKeyCommand.Execute(null);
        }

        private void OpenSshConfigMenu_Click(object sender, RoutedEventArgs e)
        {
            if (_vm.OpenSshConfigCommand.CanExecute(null)) _vm.OpenSshConfigCommand.Execute(null);
        }

        private void CleanupBlocksMenu_Click(object sender, RoutedEventArgs e)
        {
            SshAccountViewModel vm = AccountFromMenu(sender);
            if (vm == null) return;
            _vm.SelectAccount(vm);
            if (_vm.CleanupBlocksCommand.CanExecute(null)) _vm.CleanupBlocksCommand.Execute(null);
        }

        private void DeleteUserMenu_Click(object sender, RoutedEventArgs e)
        {
            SshAccountViewModel vm = AccountFromMenu(sender);
            if (vm == null) return;
            _vm.DeleteAccount(vm);
        }
    }
}
