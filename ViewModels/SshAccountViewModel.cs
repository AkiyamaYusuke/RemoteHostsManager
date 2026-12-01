using System;

namespace RemoteHosts
{
    // 一台设备上的一个 SSH 用户（表格中的一行）
    internal sealed class SshAccountViewModel : ObservableObject
    {
        private readonly DeviceViewModel _device;
        private readonly Action _changed;
        private bool _isSelected;

        public SshAccountViewModel(DeviceViewModel device, SshAccount model, Action changed)
        {
            _device = device;
            Model = model;
            _changed = changed;
        }

        public SshAccount Model { get; private set; }
        public DeviceViewModel Device { get { return _device; } }

        public string User
        {
            get { return Model.User; }
            set
            {
                string v = (value ?? "").Trim();
                if (Model.User == v) return;
                Model.User = v;
                Raise("User");
                if (_changed != null) _changed();
            }
        }

        public string Alias
        {
            get { return Model.Alias; }
            set
            {
                string v = (value ?? "").Trim();
                if (Model.Alias == v) return;
                Model.Alias = v;
                Raise("Alias");
                if (_changed != null) _changed();
            }
        }

        public string AuthState { get { return Model.SshAuth; } }
        public string AuthText { get { return "● " + AuthTextOnly(Model.SshAuth); } }

        public bool IsSelected
        {
            get { return _isSelected; }
            set { Set(ref _isSelected, value); }
        }

        public void RaiseAll()
        {
            Raise("User");
            Raise("Alias");
            Raise("AuthState");
            Raise("AuthText");
        }

        public static string AuthTextOnly(string state)
        {
            switch (state)
            {
                case "ok": return "可用";
                case "denied": return "未授权";
                case "nokey": return "无密钥";
                case "nouser": return "无用户";
                case "refused": return "拒绝";
                case "timeout": return "超时";
                case "fail": return "失败";
                default: return "未知";
            }
        }
    }
}
