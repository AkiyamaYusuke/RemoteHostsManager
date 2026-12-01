using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace RemoteHosts
{
    internal enum MessageDialogKind
    {
        Info,
        Error,
        Question
    }

    // 主题化消息框：替代系统 MessageBox，跟随亮/暗主题和按钮样式
    public partial class MessageDialogWindow : Window
    {
        public MessageDialogWindow()
        {
            InitializeComponent();
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) Close();
            };
        }

        internal static bool Show(Window owner, string message, string title,
                                  MessageDialogKind kind, bool confirm)
        {
            var w = new MessageDialogWindow();
            if (owner != null && owner.IsVisible)
            {
                w.Owner = owner;
                w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            w.Configure(message, title, kind, confirm);
            return w.ShowDialog() == true;
        }

        private void Configure(string message, string title, MessageDialogKind kind, bool confirm)
        {
            Title = string.IsNullOrWhiteSpace(title) ? "Remote Hosts Manager" : title;
            MessageText.Text = message ?? "";
            CancelButton.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;

            switch (kind)
            {
                case MessageDialogKind.Error:
                    TitleText.Text = "错误";
                    IconText.Text = "";
                    IconText.Foreground = FindBrush("Danger", Brushes.IndianRed);
                    IconBadge.Background = FindBrush("DangerSurface", Brushes.MistyRose);
                    OkButton.Content = "知道了";
                    break;

                case MessageDialogKind.Question:
                    TitleText.Text = "请确认";
                    IconText.Text = "";
                    IconText.Foreground = FindBrush("Accent", Brushes.DodgerBlue);
                    IconBadge.Background = FindBrush("SelectionBg", Brushes.AliceBlue);
                    OkButton.Content = "确定";
                    CancelButton.IsCancel = true;
                    break;

                default:
                    TitleText.Text = "提示";
                    IconText.Text = "";
                    IconText.Foreground = FindBrush("Accent", Brushes.DodgerBlue);
                    IconBadge.Background = FindBrush("SelectionBg", Brushes.AliceBlue);
                    OkButton.Content = "知道了";
                    break;
            }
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

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
