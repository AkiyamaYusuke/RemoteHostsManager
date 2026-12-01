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
            MessageBox.Show(_owner, message, "Remote Hosts Manager", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        public void ShowError(string message)
        {
            MessageBox.Show(_owner, message, "Remote Hosts Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        public bool Confirm(string message)
        {
            return MessageBox.Show(_owner, message, "Remote Hosts Manager",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
        }
    }
}
