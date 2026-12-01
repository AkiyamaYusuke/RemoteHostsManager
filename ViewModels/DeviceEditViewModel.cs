using System;

namespace RemoteHosts
{
    // 编辑设备级信息：名称、主机名、hosts 别名、是否启用。
    // SSH 用户与 Host 名称在 AccountEditViewModel 中编辑。
    internal sealed class DeviceEditViewModel : ObservableObject
    {
        private readonly Func<DeviceEditViewModel, string> _validate;

        private string _name, _hostname, _extra;
        private bool _enabled;
        private string _errorText = "";

        public DeviceEditViewModel(Device model, Func<DeviceEditViewModel, string> validate)
        {
            _validate = validate;
            _name = model.Name;
            _hostname = model.Hostname;
            _extra = DeviceStore.NormalizeExtra(model.Extra);
            _enabled = model.Enabled;
            Validate();
        }

        public string Name { get { return _name; } set { if (Set(ref _name, value)) Validate(); } }
        public string Hostname { get { return _hostname; } set { if (Set(ref _hostname, value)) Validate(); } }
        public string Extra { get { return _extra; } set { if (Set(ref _extra, value)) Validate(); } }
        public bool Enabled { get { return _enabled; } set { Set(ref _enabled, value); } }

        public string ErrorText
        {
            get { return _errorText; }
            private set { Set(ref _errorText, value); Raise("IsValid"); }
        }

        public bool IsValid { get { return string.IsNullOrEmpty(_errorText); } }

        public void ApplyTo(Device d)
        {
            d.Name = (Name ?? "").Trim();
            d.Hostname = (Hostname ?? "").Trim();
            d.Extra = DeviceStore.NormalizeExtra(Extra);
            d.Enabled = Enabled;
        }

        public string NormalizedExtra
        {
            get
            {
                string norm;
                DeviceStore.ValidateExtra(Extra, out norm);
                return norm;
            }
        }

        private void Validate()
        {
            ErrorText = _validate == null ? "" : (_validate(this) ?? "");
        }
    }
}
