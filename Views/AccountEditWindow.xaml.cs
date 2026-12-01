using System.Windows;

namespace RemoteHosts
{
    public partial class AccountEditWindow : Window
    {
        public AccountEditWindow()
        {
            InitializeComponent();
            SourceInitialized += delegate { ThemeManager.ApplyWindowChrome(this); };
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            AccountEditViewModel vm = DataContext as AccountEditViewModel;
            if (vm != null && vm.IsValid) DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
