using System.Windows;

namespace RemoteHosts
{
    internal sealed class WpfDialogService : IDialogService
    {
        private readonly Window _owner;

        public WpfDialogService(Window owner)
        {
            _owner = owner;
        }

        public bool ShowEdit(DeviceEditViewModel vm)
        {
            DeviceEditWindow w = new DeviceEditWindow { DataContext = vm, Owner = _owner };
            return w.ShowDialog() == true;
        }

        public bool ShowAccountEdit(AccountEditViewModel vm)
        {
            AccountEditWindow w = new AccountEditWindow { DataContext = vm, Owner = _owner };
            return w.ShowDialog() == true;
        }

        public void ShowDetails(DeviceDetailsViewModel vm)
        {
            DeviceDetailsWindow w = new DeviceDetailsWindow { DataContext = vm, Owner = _owner };
            w.ShowDialog();
        }

        public bool ShowSettings(SettingsViewModel vm)
        {
            SettingsWindow w = new SettingsWindow { DataContext = vm, Owner = _owner };
            return w.ShowDialog() == true;
        }

        public void ShowMessage(string message)
        {
            MessageDialogWindow.Show(_owner, message, "Remote Hosts Manager", MessageDialogKind.Info, false);
        }

        public void ShowError(string message)
        {
            MessageDialogWindow.Show(_owner, message, "Remote Hosts Manager", MessageDialogKind.Error, false);
        }

        public bool Confirm(string message)
        {
            return MessageDialogWindow.Show(_owner, message, "Remote Hosts Manager", MessageDialogKind.Question, true);
        }

        public IScanProgress ShowScanProgress(string title, string status)
        {
            var w = new ScanProgressWindow();
            if (_owner != null && _owner.IsVisible)
            {
                w.Owner = _owner;
                w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            w.Configure(title, status);
            if (_owner != null) _owner.IsEnabled = false;
            w.Closed += delegate { if (_owner != null) _owner.IsEnabled = true; };
            try
            {
                w.Show();
            }
            catch
            {
                if (_owner != null) _owner.IsEnabled = true;
                throw;
            }
            return w;
        }
    }
}
