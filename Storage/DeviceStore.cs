using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RemoteHosts
{
    internal class DeviceStore
    {
        // 文件格式 v2：
        //   # RemoteHostsManager devices v2
        //   D  enabled  name  hostname  extra  lastIp  ...
        //   U  user  alias  sshAuth  sshErr
        // 一个 D 后面紧跟它的所有 U；U 属于最近一个 D。
        // 旧版（每行 = 设备 + 用户）在加载时自动迁移。
        private const string HeaderV2 = "# RemoteHostsManager devices v2";

        public List<Device> Devices = new List<Device>();

        public static DeviceStore Load()
        {
            DeviceStore s = new DeviceStore();
            try
            {
                if (!File.Exists(AppPaths.DevicesPath)) return s;
                string[] lines = File.ReadAllLines(AppPaths.DevicesPath)
                    .Where(l => !string.IsNullOrWhiteSpace(l))
                    .ToArray();
                if (lines.Length == 0) return s;

                if (lines[0].Trim() == HeaderV2)
                {
                    s.LoadV2(lines);
                }
                else
                {
                    s.LoadLegacy(lines);
                    // 旧格式迁移后立即落盘为 v2，并保留一份原文件备份
                    try { File.Copy(AppPaths.DevicesPath, AppPaths.DevicesPath + ".v1.bak", true); }
                    catch { }
                    s.Save();
                }
            }
            catch { }
            return s;
        }

        private void LoadV2(string[] lines)
        {
            Device current = null;
            for (int i = 1; i < lines.Length; i++)
            {
                string[] p = lines[i].Split('\t');
                string kind = GetAt(p, 0);
                if (kind == "D")
                {
                    Device d = new Device();
                    d.Enabled    = GetAt(p, 1) == "1";
                    d.Name       = U(GetAt(p, 2));
                    d.Hostname   = U(GetAt(p, 3));
                    d.Extra      = NormalizeExtra(U(GetAt(p, 4)));
                    d.LastIp     = U(GetAt(p, 5));
                    d.LastResult = U(GetAt(p, 6));
                    d.Mac        = U(GetAt(p, 7));
                    d.Services   = U(GetAt(p, 8));
                    d.Rtt        = U(GetAt(p, 9));
                    d.SshBanner  = U(GetAt(p, 10));
                    d.HostKey    = U(GetAt(p, 11));
                    d.RdpCert    = U(GetAt(p, 12));
                    d.LastSeen   = U(GetAt(p, 13));
                    d.Os         = U(GetAt(p, 14));
                    d.Kernel     = U(GetAt(p, 15));
                    Devices.Add(d);
                    current = d;
                }
                else if (kind == "U" && current != null)
                {
                    string user = U(GetAt(p, 1));
                    if (string.IsNullOrWhiteSpace(user)) continue;
                    if (current.Accounts.Any(a => SameUser(a.User, user))) continue;
                    current.Accounts.Add(new SshAccount
                    {
                        User = user,
                        Alias = U(GetAt(p, 2)),
                        SshAuth = U(GetAt(p, 3)),
                        SshErr = U(GetAt(p, 4))
                    });
                }
            }

            // 兜底：没有用户行的设备补一个默认账号，避免界面上出现空设备块
            foreach (Device d in Devices)
                if (d.Accounts.Count == 0)
                    d.Accounts.Add(NewDefaultAccount(d));
        }

        // 旧版每行 = (设备 + 一个 SSH 用户)。按设备主机名归并：
        // hosts 别名取各行的并集，认证状态/别名归到各自用户。
        private void LoadLegacy(string[] lines)
        {
            var byKey = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
            var extras = new Dictionary<Device, List<string>>();

            for (int i = 1; i < lines.Length; i++)
            {
                string[] p = lines[i].Split('\t');
                string name = U(GetAt(p, 0));
                string hostname = U(GetAt(p, 1));
                string alias = U(GetAt(p, 2));
                string user = U(GetAt(p, 3));
                string en = U(GetAt(p, 4));
                string extra = NormalizeExtra(U(GetAt(p, 7)));

                string key = !string.IsNullOrWhiteSpace(hostname)
                    ? hostname
                    : (!string.IsNullOrWhiteSpace(name) ? name.ToLowerInvariant() + ".local" : "");
                if (key.Length == 0) continue;

                Device d;
                if (!byKey.TryGetValue(key, out d))
                {
                    d = new Device();
                    d.Name       = name;
                    d.Hostname   = hostname;
                    d.Extra      = extra;
                    d.Enabled    = en == "1" || en.Equals("true", StringComparison.OrdinalIgnoreCase);
                    d.LastIp     = U(GetAt(p, 5));
                    d.LastResult = U(GetAt(p, 6));
                    d.Mac        = U(GetAt(p, 8));
                    d.Services   = U(GetAt(p, 9));
                    d.Rtt        = U(GetAt(p, 10));
                    d.SshBanner  = U(GetAt(p, 11));
                    d.HostKey    = U(GetAt(p, 12));
                    d.RdpCert    = U(GetAt(p, 13));
                    d.LastSeen   = U(GetAt(p, 14));
                    d.Os         = U(GetAt(p, 17));
                    d.Kernel     = U(GetAt(p, 18));
                    byKey[key] = d;
                    extras[d] = new List<string>(SplitNames(extra));
                    Devices.Add(d);
                }
                else
                {
                    d.Enabled = d.Enabled || en == "1" || en.Equals("true", StringComparison.OrdinalIgnoreCase);
                    if (string.IsNullOrWhiteSpace(d.LastIp)) d.LastIp = U(GetAt(p, 5));
                    if (string.IsNullOrWhiteSpace(d.LastResult) || d.LastResult != "ok")
                    {
                        string r = U(GetAt(p, 6));
                        if (!string.IsNullOrWhiteSpace(r)) d.LastResult = r;
                    }
                    FillIfEmpty(ref d.Mac, p, 8);
                    FillIfEmpty(ref d.Services, p, 9);
                    FillIfEmpty(ref d.Rtt, p, 10);
                    FillIfEmpty(ref d.SshBanner, p, 11);
                    FillIfEmpty(ref d.HostKey, p, 12);
                    FillIfEmpty(ref d.RdpCert, p, 13);
                    FillIfEmpty(ref d.LastSeen, p, 14);
                    FillIfEmpty(ref d.Os, p, 17);
                    FillIfEmpty(ref d.Kernel, p, 18);
                    foreach (string a in SplitNames(extra))
                    {
                        if (!extras[d].Any(x => string.Equals(x, a, StringComparison.OrdinalIgnoreCase)))
                            extras[d].Add(a);
                    }
                }

                if (string.IsNullOrWhiteSpace(user)) user = Environment.UserName;
                if (!d.Accounts.Any(a => SameUser(a.User, user)))
                {
                    d.Accounts.Add(new SshAccount
                    {
                        User = user,
                        Alias = alias,
                        SshAuth = U(GetAt(p, 15)),
                        SshErr = U(GetAt(p, 16))
                    });
                }
            }

            foreach (Device d in Devices)
            {
                List<string> list;
                if (extras.TryGetValue(d, out list) && list.Count > 0)
                    d.Extra = string.Join(", ", list.ToArray());
            }
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine(HeaderV2);
                foreach (Device d in Devices)
                {
                    sb.AppendLine(string.Join("\t", new string[]
                    {
                        "D", d.Enabled ? "1" : "0", S(d.Name), S(d.Hostname), S(d.Extra),
                        S(d.LastIp), S(d.LastResult), S(d.Mac), S(d.Services), S(d.Rtt),
                        S(d.SshBanner), S(d.HostKey), S(d.RdpCert), S(d.LastSeen),
                        S(d.Os), S(d.Kernel)
                    }));
                    foreach (SshAccount a in d.Accounts)
                    {
                        sb.AppendLine(string.Join("\t", new string[]
                        {
                            "U", S(a.User), S(a.Alias), S(a.SshAuth), S(a.SshErr)
                        }));
                    }
                }
                File.WriteAllText(AppPaths.DevicesPath, sb.ToString(), new UTF8Encoding(true));
            }
            catch { }
        }

        // 首次运行时从现有 hosts 的 .local 条目迁移
        public void SeedFromHostsIfEmpty()
        {
            if (Devices.Count > 0) return;
            try
            {
                if (!File.Exists(AppPaths.HostsPath)) return;
                foreach (string line in File.ReadAllLines(AppPaths.HostsPath))
                {
                    string t = line.Trim();
                    if (t.Length == 0 || t.StartsWith("#")) continue;
                    string[] parts = t.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2) continue;
                    string ip = parts[0];
                    for (int k = 1; k < parts.Length; k++)
                    {
                        string hn = parts[k];
                        if (hn.IndexOf(".local", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        string shortName = hn.Substring(0, hn.Length - 6);
                        Device d = new Device();
                        d.Enabled = true;
                        d.Name = shortName;
                        d.Hostname = hn;
                        d.LastIp = ip;
                        d.LastResult = "从 hosts 迁移";
                        d.Accounts.Add(new SshAccount
                        {
                            User = Environment.UserName,
                            Alias = DeriveAlias(shortName)
                        });
                        Devices.Add(d);
                    }
                }
                if (Devices.Count > 0) Save();
            }
            catch { }
        }

        public static SshAccount NewDefaultAccount(Device d)
        {
            string user = Environment.UserName;
            string baseAlias = DeriveAlias((d.Name ?? "") + "-" + user);
            if (string.IsNullOrWhiteSpace(baseAlias)) baseAlias = DeriveAlias(d.Name ?? "");
            if (string.IsNullOrWhiteSpace(baseAlias)) baseAlias = "host";
            return new SshAccount { User = user, Alias = baseAlias };
        }

        // 校验并规范化别名：逗号或空格二选一，不能混用。
        // 返回错误信息（空 = 合法），normalized 输出 "a, b, c" 形式。
        public static string ValidateExtra(string text, out string normalized)
        {
            normalized = "";
            if (string.IsNullOrWhiteSpace(text)) return "";

            bool hasListSep = text.IndexOf(',') >= 0 || text.IndexOf(';') >= 0;

            if (hasListSep)
            {
                // 逗号模式：允许逗号后的空格（"a, b, c"），但单个别名内部不能再有空格
                List<string> names = new List<string>();
                foreach (string raw in text.Split(new char[] { ',', ';' }))
                {
                    string s = raw.Trim();
                    if (s.Length == 0) continue;
                    if (s.IndexOf(' ') >= 0 || s.IndexOf('\t') >= 0)
                        return "别名分隔符混用（逗号分隔时单个别名不能含空格）：" + text.Trim();
                    bool dup = false;
                    foreach (string x in names)
                    {
                        if (string.Equals(x, s, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    }
                    if (!dup) names.Add(s);
                }
                normalized = string.Join(", ", names);
                return "";
            }

            // 空格模式
            List<string> list = new List<string>();
            foreach (string p in text.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = p.Trim();
                if (s.Length == 0) continue;
                if (s.IndexOf(',') >= 0 || s.IndexOf(';') >= 0)
                    return "别名分隔符混用（不能同时用逗号和空格）：" + text.Trim();
                bool dup = false;
                foreach (string x in list)
                {
                    if (string.Equals(x, s, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                }
                if (!dup) list.Add(s);
            }
            normalized = string.Join(", ", list);
            return "";
        }

        public static string NormalizeExtra(string text)
        {
            string norm;
            string err = ValidateExtra(text, out norm);
            return err.Length == 0 ? norm : (text ?? "").Trim();
        }

        public static string DeriveAlias(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            StringBuilder sb = new StringBuilder();
            foreach (char c in name.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.') sb.Append(c);
                else if (c == ' ') sb.Append('-');
            }
            string s = sb.ToString().Trim('-', '.');
            return s;
        }

        public static bool SameUser(string a, string b)
        {
            return string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        // 主机名 / SSH 用户 / Host 名称只允许安全字符，避免写入 ssh 配置、hosts 或命令行时被注入
        public static bool IsSafeToken(string s)
        {
            return !string.IsNullOrEmpty(s) && Regex.IsMatch(s, @"^[A-Za-z0-9._-]+$");
        }

        public static string[] SplitNames(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new string[0];
            return text.Split(new char[] { ' ', '\t', ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static void FillIfEmpty(ref string field, string[] p, int i)
        {
            if (string.IsNullOrWhiteSpace(field)) field = U(GetAt(p, i));
        }

        private static string GetAt(string[] p, int i)
        {
            return (p != null && i < p.Length) ? p[i] : "";
        }

        private static string U(string v)
        {
            if (string.IsNullOrEmpty(v)) return "";
            string s = v.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
            {
                s = s.Substring(1, s.Length - 2).Replace("\"\"", "\"");
            }
            return s;
        }

        private static string S(string v)
        {
            return (v ?? "").Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
        }
    }
}
