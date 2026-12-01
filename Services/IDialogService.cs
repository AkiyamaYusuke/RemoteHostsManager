namespace RemoteHosts
{
    // ViewModel 不直接引用 Window/MessageBox，统一走对话框服务
    internal interface IDialogService
    {
        bool ShowEdit(DeviceEditViewModel vm);
        bool ShowAccountEdit(AccountEditViewModel vm);
        void ShowDetails(DeviceDetailsViewModel vm);
        bool ShowSettings(SettingsViewModel vm);
        void ShowMessage(string message);
        void ShowError(string message);
        bool Confirm(string message);
    }
}
