using System.Windows;

namespace RemoteHosts
{
    public partial class DeviceDetailsWindow : Window
    {
        public DeviceDetailsWindow()
        {
            InitializeComponent();
            SourceInitialized += delegate { ThemeManager.ApplyWindowChrome(this); };
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
