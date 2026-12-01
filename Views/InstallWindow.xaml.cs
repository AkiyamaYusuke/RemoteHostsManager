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

            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择安装目录";
                dlg.ShowNewFolderButton = true;
                if (!string.IsNullOrWhiteSpace(vm.InstallDir)) dlg.SelectedPath = vm.InstallDir;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    vm.InstallDir = dlg.SelectedPath;
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
