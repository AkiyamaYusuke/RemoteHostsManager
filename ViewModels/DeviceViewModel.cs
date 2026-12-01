using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;

namespace RemoteHosts
{
    // 一台设备的界面模型：设备级字段只保存/显示一份，用户列表按行展开。
    internal sealed class DeviceViewModel : ObservableObject
    {
        private readonly Action<DeviceViewModel> _changed;
        private bool _isSelected;

        public DeviceViewModel(Device model, Action<DeviceViewModel> changed)
        {
            Model = model;
            _changed = changed;
            Users = new ObservableCollection<SshAccountViewModel>(
                model.Accounts.Select(a => new SshAccountViewModel(this, a, OnAccountChanged)));
        }

        public Device Model { get; private set; }
        public ObservableCollection<SshAccountViewModel> Users { get; private set; }

        // 设备清单里的只读条目：勾选框禁用，不参与 hosts/SSH/删除等管理操作
        public bool IsManaged { get { return !Model.InventoryOnly; } }

        public string InventoryStatusText
        {
            get
            {
                if (!Model.InventoryOnly) return "可管理";
                if (Model.LastResult == "已管理") return "已管理";
                return string.IsNullOrWhiteSpace(Model.Services) ? "不可管理" : "可添加";
            }
        }

        public string ServicesText
        {
            get { return string.IsNullOrWhiteSpace(Model.Services) ? "—" : Model.Services; }
        }

        public string SystemText
        {
            get
            {
                string s = OsText();
                return string.IsNullOrWhiteSpace(s) ? "—" : s;
            }
        }

        // -------- 设备级可编辑 --------
        public bool Enabled
        {
            get { return Model.Enabled; }
            set
            {
                if (Model.Enabled == value) return;
                Model.Enabled = value;
                Raise("Enabled");
                if (_changed != null) _changed(this);
            }
        }

        public string Name
        {
            get { return Model.Name; }
            set
            {
                string v = (value ?? "").Trim();
                if (Model.Name == v) return;
                Model.Name = v;
                Raise("Name");
                Raise("TooltipText");
                if (_changed != null) _changed(this);
            }
        }

        public string Hostname
        {
            get { return Model.Hostname; }
            set
            {
                string v = (value ?? "").Trim();
                if (Model.Hostname == v) return;
                Model.Hostname = v;
                Raise("Hostname");
                Raise("TooltipText");
                if (_changed != null) _changed(this);
            }
        }

        // hosts 别名（设备级，所有用户共用）
        public string Extra
        {
            get { return Model.Extra; }
            set
            {
                string v = DeviceStore.NormalizeExtra(value);
                if (Model.Extra == v) return;
                Model.Extra = v;
                Raise("Extra");
                Raise("ExtraText");
                Raise("TooltipText");
                if (_changed != null) _changed(this);
            }
        }

        public string ExtraText
        {
            get { return string.IsNullOrWhiteSpace(Model.Extra) ? "—" : Model.Extra; }
        }

        // -------- 设备级只读 --------
        public string LastIp { get { return Model.LastIp; } }
        public string LastResult { get { return Model.LastResult; } }
        public string Mac { get { return Model.Mac; } }
        public string LastSeen { get { return Model.LastSeen; } }

        public string ResultText
        {
            get
            {
                string r = (Model.LastResult ?? "").Trim();
                switch (r)
                {
                    case "": return "—";
                    case "ok": return "已更新";
                    case "已发现用户": return "已发现";
                    default: return r;
                }
            }
        }

        public string DetailText
        {
            get
            {
                var lines = new List<string>();
                if (!string.IsNullOrWhiteSpace(Model.LastIp)) lines.Add("IP: " + Model.LastIp);
                if (!string.IsNullOrWhiteSpace(Model.Mac)) lines.Add("MAC: " + Model.Mac);
                if (!string.IsNullOrWhiteSpace(Model.Services)) lines.Add("服务: " + Model.Services);
                if (!string.IsNullOrWhiteSpace(Model.Os)) lines.Add("系统: " + Model.Os);
                if (!string.IsNullOrWhiteSpace(Model.Kernel)) lines.Add("内核: " + Model.Kernel);
                if (string.IsNullOrWhiteSpace(Model.Os) && string.IsNullOrWhiteSpace(Model.Kernel))
                {
                    string os = OsText();
                    if (!string.IsNullOrWhiteSpace(os)) lines.Add("系统: " + os);
                }
                if (!string.IsNullOrWhiteSpace(Model.Rtt)) lines.Add("延迟: " + Model.Rtt + " ms");
                if (!string.IsNullOrWhiteSpace(Model.RdpCert)) lines.Add("RDP 证书: " + Model.RdpCert);
                if (!string.IsNullOrWhiteSpace(Model.LastSeen)) lines.Add("更新: " + Model.LastSeen);
                if (lines.Count == 0) lines.Add("（暂无详情，右键「设备详情…」刷新）");
                return string.Join("\r\n", lines.ToArray());
            }
        }

        public string TooltipText
        {
            get
            {
                var sb = new StringBuilder();
                sb.AppendLine("设备: " + Model.Name);
                sb.AppendLine("主机名: " + Model.Hostname);
                if (!string.IsNullOrWhiteSpace(Model.LastIp)) sb.AppendLine("IP: " + Model.LastIp);
                if (!string.IsNullOrWhiteSpace(Model.Extra)) sb.AppendLine("别名: " + Model.Extra);
                if (Model.InventoryOnly) sb.AppendLine("状态: " + InventoryStatusText);
                else if (!string.IsNullOrWhiteSpace(Model.LastResult)) sb.AppendLine("hosts 更新: " + ResultText);
                if (!string.IsNullOrWhiteSpace(Model.LastSeen)) sb.AppendLine("最近更新: " + Model.LastSeen);
                if (!Model.InventoryOnly)
                    sb.AppendLine("SSH 用户: " + string.Join(", ", Model.Accounts.Select(a => a.User).ToArray()));
                return sb.ToString().TrimEnd();
            }
        }

        public bool IsSelected
        {
            get { return _isSelected; }
            set { Set(ref _isSelected, value); }
        }

        public void OnAccountChanged()
        {
            if (_changed != null) _changed(this);
        }

        public void RaiseAll()
        {
            Raise("Enabled");
            Raise("Name");
            Raise("Hostname");
            Raise("Extra");
            Raise("ExtraText");
            Raise("ResultText");
            Raise("LastIp");
            Raise("LastResult");
            Raise("Mac");
            Raise("LastSeen");
            Raise("DetailText");
            Raise("TooltipText");
            Raise("IsManaged");
            Raise("InventoryStatusText");
            Raise("ServicesText");
            Raise("SystemText");
            foreach (SshAccountViewModel a in Users) a.RaiseAll();
        }

        private string OsText()
        {
            if (!string.IsNullOrWhiteSpace(Model.Os))
            {
                return Model.Os + (string.IsNullOrWhiteSpace(Model.Kernel) ? "" : ",KERNEL=" + Model.Kernel);
            }
            string b = Model.SshBanner ?? "";
            if (b.StartsWith("SSH-2.0-", StringComparison.OrdinalIgnoreCase)) return b.Substring(8);
            if (b.StartsWith("SSH-1.99-", StringComparison.OrdinalIgnoreCase)) return b.Substring(9);
            return b;
        }
    }
}
