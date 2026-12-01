using System;

namespace RemoteHosts
{
    // 编辑某台设备上的一个 SSH 用户：登录名 + Host 名称。
    internal sealed class AccountEditViewModel : ObservableObject
    {
        private readonly Func<AccountEditViewModel, string> _validate;
        private readonly Device _device;

        private string _user, _alias;
        private string _errorText = "";

        public AccountEditViewModel(Device device, SshAccount model, Func<AccountEditViewModel, string> validate)
        {
            _device = device;
            _validate = validate;
            _user = model.User;
            _alias = model.Alias;
            Validate();
        }

        public string DeviceName { get { return string.IsNullOrWhiteSpace(_device.Name) ? _device.Hostname : _device.Name; } }
        public string DeviceHostname { get { return _device.Hostname; } }

        public string User { get { return _user; } set { if (Set(ref _user, value)) Validate(); } }
        public string Alias { get { return _alias; } set { if (Set(ref _alias, value)) Validate(); } }

        public string ErrorText
        {
            get { return _errorText; }
            private set { Set(ref _errorText, value); Raise("IsValid"); }
        }

        public bool IsValid { get { return string.IsNullOrEmpty(_errorText); } }

        public void ApplyTo(SshAccount a)
        {
            a.User = (User ?? "").Trim();
            a.Alias = (Alias ?? "").Trim();
            if (a.Alias.Length == 0)
            {
                string derived = DeviceStore.DeriveAlias(_device.Name + "-" + a.User);
                a.Alias = string.IsNullOrWhiteSpace(derived) ? DeviceStore.DeriveAlias(_device.Name) : derived;
            }
        }

        private void Validate()
        {
            ErrorText = _validate == null ? "" : (_validate(this) ?? "");
        }
    }
}
