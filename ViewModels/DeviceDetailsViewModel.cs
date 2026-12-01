using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Input;

namespace RemoteHosts
{
    internal sealed class DeviceDetailsViewModel : ObservableObject
    {
        private readonly Device _device;
        private readonly SshAccount _account;
        private readonly IEngine _engine;
        private readonly Action _save;
        private string _text = "";

        public DeviceDetailsViewModel(Device device, SshAccount account, IEngine engine, Action save)
        {
            _device = device;
            _account = account ?? (device.Accounts.Count > 0 ? device.Accounts[0] : new SshAccount());
            _engine = engine;
            _save = save;
            RefreshCommand = new RelayCommand(delegate { Refresh(); });
            CopyCommand = new RelayCommand(delegate
            {
                try { System.Windows.Clipboard.SetText(Text); }
                catch { }
            });
            BuildText();
        }

        public string Title { get { return "设备详情 - " + _device.Name; } }
        public string Text { get { return _text; } private set { Set(ref _text, value); } }
        public ICommand RefreshCommand { get; private set; }
        public ICommand CopyCommand { get; private set; }

        private void Refresh()
        {
            string target = !string.IsNullOrWhiteSpace(_device.LastIp)
                ? _device.LastIp
                : (!string.IsNullOrWhiteSpace(_device.Hostname) ? _device.Hostname : _device.Name);

            string outp = _engine.Details(" -Target \"" + target + "\" -User \"" + (_account.User ?? "") + "\"");
            Dictionary<string, string> kv = ParseKv(outp);

            if (Get(kv, "IP").Length > 0) _device.LastIp = Get(kv, "IP");
            _device.Mac = Get(kv, "MAC");
            _device.Services = Get(kv, "SERVICES");
            _device.Rtt = Get(kv, "RTT");
            _device.SshBanner = Get(kv, "SSH_BANNER");
            _device.HostKey = Get(kv, "HOSTKEY");
            _device.RdpCert = Get(kv, "RDP_CERT");
            _account.SshAuth = Get(kv, "SSH_AUTH");
            _account.SshErr = Get(kv, "SSH_ERR");
            _device.Os = Get(kv, "OS");
            _device.Kernel = Get(kv, "KERNEL");
            _device.LastSeen = Get(kv, "LAST_SEEN");

            if (_save != null) _save();
            BuildText();
            Raise("Title");
        }

        private void BuildText()
        {
            var sb = new StringBuilder();
            sb.AppendLine("名称        : " + _device.Name);
            sb.AppendLine("主机名/FQDN : " + _device.Hostname);
            sb.AppendLine("IP          : " + _device.LastIp);
            sb.AppendLine("MAC         : " + _device.Mac);
            sb.AppendLine("开放服务    : " + _device.Services);
            string os = string.IsNullOrWhiteSpace(_device.Os)
                ? _device.SshBanner
                : _device.Os + (string.IsNullOrWhiteSpace(_device.Kernel) ? "" : ",KERNEL=" + _device.Kernel);
            sb.AppendLine("系统        : " + os);
            sb.AppendLine("SSH banner  : " + _device.SshBanner);
            sb.AppendLine("延迟        : " + (string.IsNullOrEmpty(_device.Rtt) ? "" : _device.Rtt + " ms"));
            sb.AppendLine("RDP 证书    : " + _device.RdpCert);
            if (!string.IsNullOrEmpty(_device.HostKey))
            {
                sb.AppendLine("公钥指纹    : " + _device.HostKey);
                sb.AppendLine("              （SHA256 公钥指纹，非私钥，不能用于登录）");
            }
            sb.AppendLine();
            sb.AppendLine("SSH 用户    : " + _account.User);
            sb.AppendLine("Host 名称   : " + _account.Alias);
            sb.AppendLine("SSH 状态    : " + SshAccountViewModel.AuthTextOnly(_account.SshAuth) +
                          (string.IsNullOrEmpty(_account.SshErr) ? "" : "（" + _account.SshErr + "）"));
            sb.AppendLine("别名（hosts）: " + _device.Extra);
            sb.AppendLine("最近更新    : " + _device.LastSeen);
            Text = sb.ToString();
        }

        private static Dictionary<string, string> ParseKv(string text)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return d;
            foreach (string line in text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                int i = line.IndexOf('=');
                if (i <= 0) continue;
                d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }
            return d;
        }

        private static string Get(Dictionary<string, string> d, string key)
        {
            string v;
            return d.TryGetValue(key, out v) ? v : "";
        }
    }
}
