using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RemoteHosts
{
    // 扫描进度/结果窗口：点击扫描后立即出现，先显示转圈动画，完成后原地显示结果
    public partial class ScanProgressWindow : Window, IScanProgress
    {
        private bool _scanning = true;
        private bool _completed;

        public ScanProgressWindow()
        {
            InitializeComponent();
            Closing += OnClosing;
        }

        public void Configure(string title, string status)
        {
            Title = title;
            TitleText.Text = "扫描设备";
            StatusText.Text = status ?? "";
            ScanningPanel.Visibility = Visibility.Visible;
            ResultPanel.Visibility = Visibility.Collapsed;
            OkButton.Visibility = Visibility.Collapsed;
            CloseButton.Visibility = Visibility.Collapsed;
            _scanning = true;
            _completed = false;
        }

        public void SetStatus(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new System.Action(delegate { SetStatus(text); }));
                return;
            }
            StatusText.Text = text;
        }

        public void Complete(string title, string message, bool success)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new System.Action(delegate { Complete(title, message, success); }));
                return;
            }
            if (_completed) return;
            _completed = true;
            _scanning = false;

            Title = title;
            ScanningPanel.Visibility = Visibility.Collapsed;

            ResultTitle.Text = success ? "扫描完成" : "扫描失败";
            IconText.Text = success ? "" : "";
            IconText.Foreground = FindBrush(success ? "Success" : "Danger",
                                           success ? Brushes.SeaGreen : Brushes.IndianRed);
            IconBadge.Background = FindBrush(success ? "SuccessSurface" : "DangerSurface",
                                             success ? Brushes.Honeydew : Brushes.MistyRose);

            ResultText.Text = message ?? "";
            ResultPanel.Visibility = Visibility.Visible;
            OkButton.Visibility = Visibility.Visible;
            CloseButton.Visibility = Visibility.Visible;
        }

        private Brush FindBrush(string key, Brush fallback)
        {
            object v = TryFindResource(key);
            if (v is Brush) return (Brush)v;
            if (Application.Current != null)
            {
                v = Application.Current.TryFindResource(key);
                if (v is Brush) return (Brush)v;
            }
            return fallback;
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            // 扫描过程中不允许关闭，避免结果无处展示
            if (_scanning) e.Cancel = true;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
