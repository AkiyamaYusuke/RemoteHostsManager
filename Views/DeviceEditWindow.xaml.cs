using System.Windows;

namespace RemoteHosts
{
    public partial class DeviceEditWindow : Window
    {
        public DeviceEditWindow()
        {
            InitializeComponent();
            SourceInitialized += delegate { ThemeManager.ApplyWindowChrome(this); };
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            DeviceEditViewModel vm = DataContext as DeviceEditViewModel;
            if (vm != null && vm.IsValid) DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
