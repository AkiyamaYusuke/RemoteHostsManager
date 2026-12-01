using System;
using System.Collections.Generic;
using System.Text;

namespace RemoteHosts
{
    // 设备：一台物理主机。以下字段由该设备上的所有 SSH 用户共享。
    // 用户相关的信息（登录名、Host 名称、认证状态）放在 SshAccount 里。
    internal sealed class Device
    {
        public bool Enabled = true;
        public string Name = "";
        public string Hostname = "";

        // true = 只出现在「局域网设备清单」里的只读条目，不持久化、不参与管理
        public bool InventoryOnly = false;

        // hosts 文件里的别名（设备级，与 SSH 用户无关）
        public string Extra = "";

        public string LastIp = "";
        public string LastResult = "";
        public string Mac = "";
        public string Services = "";
        public string Rtt = "";
        public string SshBanner = "";
        public string HostKey = "";
        public string RdpCert = "";
        public string LastSeen = "";
        public string Os = "";
        public string Kernel = "";

        // 该设备上的 SSH 用户；至少一个
        public List<SshAccount> Accounts = new List<SshAccount>();

        public string Fqdn
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Hostname)) return Hostname.Trim();
                if (!string.IsNullOrWhiteSpace(Name)) return Name.ToLowerInvariant() + ".local";
                return "";
            }
        }
    }
}
