namespace RemoteHosts
{
    // 扫描进度窗：立即显示动画，完成后原地展示结果
    internal interface IScanProgress
    {
        void SetStatus(string text);
        void Complete(string title, string message, bool success);
    }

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
        IScanProgress ShowScanProgress(string title, string status);
    }
}
