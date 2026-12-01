using System;
using System.Windows;

namespace RemoteHosts
{
    public partial class InstallWindow : Window
    {
        public InstallWindow()
        {
            InitializeComponent();
            SourceInitialized += delegate { ThemeManager.ApplyWindowChrome(this); };
            DataContextChanged += InstallWindow_DataContextChanged;
        }

        private void InstallWindow_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            InstallerViewModel vm = e.NewValue as InstallerViewModel;
            if (vm != null) vm.Installed += delegate { Dispatcher.BeginInvoke(new Action(Close)); };
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            InstallerViewModel vm = DataContext as InstallerViewModel;
            if (vm == null) return;

            string picked = FolderPickerWindow.Pick(this, vm.InstallDir);
            if (!string.IsNullOrEmpty(picked)) vm.InstallDir = picked;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
