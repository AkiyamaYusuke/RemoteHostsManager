using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace RemoteHosts
{

    internal static class NativeEngine
    {
        public static string LastMessage = "";

        public static void Log(string msg)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LogDir);
                bool exists = File.Exists(AppPaths.LogPath);
                File.AppendAllText(AppPaths.LogPath,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + "\r\n",
                    exists ? new UTF8Encoding(false) : new UTF8Encoding(true));
            }
            catch { }
        }

        // ---------------- hosts ----------------
        public static int Update()
        {
            var store = DeviceStore.Load();
            string hostsPath = AppPaths.HostsPath;
            string[] raw;
            try { raw = File.ReadAllLines(hostsPath); }
            catch (Exception ex) { Log("读不了 hosts：" + ex.Message); return 1; }
            if (raw.Length == 0) { Log("hosts 为空，放弃"); return 1; }

            int oldCount = raw.Length;
            var lines = new List<string>(raw);
            bool changed = false;

            Log("开始运行（full 原生）");

            // 同一设备的多个 SSH 用户合并成一组：解析一次、hosts 只保留一行
            var groups = store.Devices
                .Where(d => d.Enabled)
                .GroupBy(d => FqdnOf(d), StringComparer.OrdinalIgnoreCase)
                .Where(g => !string.IsNullOrEmpty(g.Key))
                .ToList();

            foreach (var group in groups)
            {
                string fqdn = group.Key;
                var devices = group.ToList();

                var aliases = new List<string>();
                var seenAlias = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Device d in devices)
                {
                    foreach (string a in SplitNames(d.Extra))
                    {
                        if (string.Equals(a, fqdn, StringComparison.OrdinalIgnoreCase)) continue;
                        if (seenAlias.Add(a)) aliases.Add(a);
                    }
                }

                string ip = ResolveIp(fqdn, devices[0].Name);
                if (string.IsNullOrEmpty(ip))
                {
                    Log("解析失败：" + devices[0].Name + " / " + fqdn);
                    foreach (Device d in devices) d.LastResult = "解析失败";
                    continue;
                }

                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    string line = lines[i];
                    if (Regex.IsMatch(line, @"^\s*#")) continue;
                    string trimmed = line.Trim();
                    string[] tokens = Regex.Split(trimmed, @"\s+");
                    if (!tokens.Any(t => string.Equals(t, fqdn, StringComparison.OrdinalIgnoreCase))) continue;

                    int indentLen = line.Length - line.TrimStart().Length;
                    string indent = line.Substring(0, indentLen);
                    int sp = trimmed.IndexOfAny(new char[] { ' ', '\t' });
                    string suffix = sp >= 0 ? trimmed.Substring(sp) : "";
                    foreach (string a in aliases)
                    {
                        if (!Regex.IsMatch(suffix, @"(^|\s)" + Regex.Escape(a) + @"(\s|$)", RegexOptions.IgnoreCase))
                            suffix += " " + a;
                    }
                    string newLine = indent + ip + suffix;
                    if (newLine != line) { lines[i] = newLine; changed = true; }
                    found = true;
                    break;
                }

                if (!found)
                {
                    lines.Add("# auto-discovered by RemoteHostsManager");
                    string newLine = ip + " " + fqdn;
                    if (aliases.Count > 0) newLine += " " + string.Join(" ", aliases.ToArray());
                    lines.Add(newLine);
                    changed = true;
                    Log("追加 hosts：" + newLine);
                }

                foreach (Device d in devices)
                {
                    d.LastIp = ip;
                    d.LastResult = "ok";
                }
                Log("更新 " + devices[0].Name + "：" + fqdn + " -> " + ip);
            }

            store.Save();

            if (!changed) { Log("hosts 无变化"); return 0; }
            if (lines.Count < oldCount) { Log("行数异常，放弃写入"); return 1; }

            try
            {
                string tmp = hostsPath + ".new";
                File.WriteAllLines(tmp, lines.ToArray(), new UTF8Encoding(false));
                try { File.Replace(tmp, hostsPath, null); }
                catch { File.Copy(tmp, hostsPath, true); File.Delete(tmp); }
                Log("hosts 已更新");
                return 0;
            }
            catch (Exception ex)
            {
                Log("写 hosts 失败：" + ex.Message);
                return 1;
            }
        }

        private static string FqdnOf(Device d)
        {
            if (!string.IsNullOrWhiteSpace(d.Hostname)) return d.Hostname.Trim();
            if (!string.IsNullOrWhiteSpace(d.Name)) return d.Name.ToLowerInvariant() + ".local";
            return "";
        }

        // ---------------- 名称解析 ----------------
        public static string ResolveIp(string fqdn, string shortName)
        {
            string gwPrefix = GatewayPrefix();
            var localIps = LocalIPv4s();
            var names = new List<string>();
            if (!string.IsNullOrWhiteSpace(fqdn)) names.Add(fqdn);
            if (!string.IsNullOrWhiteSpace(shortName) &&
                !names.Any(n => string.Equals(n, shortName, StringComparison.OrdinalIgnoreCase)))
                names.Add(shortName);

            for (int attempt = 0; attempt < 3; attempt++)
            {
                foreach (string name in names)
                {
                    var ips = Lookup(name)
                        .Where(UsableIp)
                        .Where(ip => !localIps.Contains(ip))
                        .Distinct()
                        .ToList();

                    if (ips.Count > 0)
                    {
                        if (!string.IsNullOrEmpty(gwPrefix))
                        {
                            var same = ips.Where(ip => ip.StartsWith(gwPrefix)).ToList();
                            if (same.Count > 0) return same[0];
                        }
                        return ips[0];
                    }
                }
                if (attempt < 2) Thread.Sleep(2000);
            }
            return null;
        }

        private static List<string> Lookup(string name)
        {
            var result = new List<string>();
            if (name.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
            {
                result.AddRange(MdnsQuery(name));
                if (result.Count == 0) result.AddRange(LlmnrQuery(name));
            }
            else
            {
                result.AddRange(DnsQuery(name));
                if (result.Count == 0) result.AddRange(LlmnrQuery(name));
            }

            if (result.Count == 0)
            {
                try
                {
                    result.AddRange(Dns.GetHostAddresses(name)
                        .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                        .Select(a => a.ToString()));
                }
                catch { }
            }
            return result;
        }

        private static bool UsableIp(string ip)
        {
            IPAddress addr;
            if (!IPAddress.TryParse(ip, out addr)) return false;
            byte[] b = addr.GetAddressBytes();
            if (b.Length != 4) return false;
            if (b[0] == 0 || b[0] == 127 || b[0] == 255) return false;
            if (b[0] == 198 && b[1] == 18) return false;
            if (b[0] == 169 && b[1] == 254) return false;
            return b[0] == 10
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
        }

        private static List<string> LocalIPv4s()
        {
            var list = new List<string>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        IPAddress a = ua.Address;
                        if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = a.ToString();
                        if (s.StartsWith("127.") || s.StartsWith("169.254.") || s.StartsWith("198.18.")) continue;
                        if (!list.Contains(s)) list.Add(s);
                    }
                }
            }
            catch { }
            return list;
        }

        private static string GatewayPrefix()
        {
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    bool hasPrivate = false;
                    foreach (UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = ua.Address.ToString();
                        if (UsableIp(s)) { hasPrivate = true; break; }
                    }
                    if (!hasPrivate) continue;

                    foreach (GatewayIPAddressInformation g in ni.GetIPProperties().GatewayAddresses)
                    {
                        if (g.Address == null || g.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = g.Address.ToString();
                        int i = s.LastIndexOf('.');
                        if (i > 0) return s.Substring(0, i + 1);
                    }
                }
            }
            catch { }
            return null;
        }

        private static List<string> GetDnsServers()
        {
            var list = new List<string>();
            try
            {
                foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    foreach (IPAddress a in ni.GetIPProperties().DnsAddresses)
                    {
                        if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                        string s = a.ToString();
                        if (s == "127.0.0.1" || s.StartsWith("169.254.")) continue;
                        if (!list.Contains(s)) list.Add(s);
                    }
                }
            }
            catch { }
            return list;
        }

        private static byte[] BuildQuery(string name, ushort qtype, ushort qclass)
        {
            var ms = new MemoryStream();
            ms.WriteByte(0); ms.WriteByte(0);
            ms.WriteByte(0); ms.WriteByte(0);
            ms.WriteByte(0); ms.WriteByte(1);
            ms.WriteByte(0); ms.WriteByte(0);
            ms.WriteByte(0); ms.WriteByte(0);
            ms.WriteByte(0); ms.WriteByte(0);

            foreach (string label in name.TrimEnd('.').Split('.'))
            {
                byte[] b = Encoding.ASCII.GetBytes(label);
                ms.WriteByte((byte)b.Length);
                ms.Write(b, 0, b.Length);
            }
            ms.WriteByte(0);
            ms.WriteByte((byte)(qtype >> 8)); ms.WriteByte((byte)(qtype & 0xFF));
            ms.WriteByte((byte)(qclass >> 8)); ms.WriteByte((byte)(qclass & 0xFF));
            return ms.ToArray();
        }

        private static int SkipDnsName(byte[] d, int pos)
        {
            while (pos < d.Length)
            {
                int len = d[pos];
                if (len == 0) return pos + 1;
                if ((len & 0xC0) == 0xC0) return pos + 2;
                pos += 1 + len;
            }
            return pos;
        }

        private static List<string> ParseDnsAnswer(byte[] d)
        {
            var result = new List<string>();
            if (d == null || d.Length < 12) return result;

            int qd = (d[4] << 8) | d[5];
            int an = (d[6] << 8) | d[7];
            int pos = 12;

            for (int i = 0; i < qd && pos < d.Length; i++)
            {
                pos = SkipDnsName(d, pos);
                pos += 4;
            }

            for (int i = 0; i < an && pos + 10 <= d.Length; i++)
            {
                pos = SkipDnsName(d, pos);
                if (pos + 10 > d.Length) break;
                int type = (d[pos] << 8) | d[pos + 1];
                int cls = (d[pos + 2] << 8) | d[pos + 3];
                int rdlen = (d[pos + 8] << 8) | d[pos + 9];
                pos += 10;
                if (type == 1 && rdlen == 4 && pos + 4 <= d.Length && (cls & 0x7FFF) == 1)
                {
                    result.Add(d[pos] + "." + d[pos + 1] + "." + d[pos + 2] + "." + d[pos + 3]);
                }
                pos += rdlen;
            }
            return result;
        }

        private static List<string> UdpQuery(string server, int port, string name, bool unicast, int timeoutMs)
        {
            var result = new List<string>();
            try
            {
                using (var udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = timeoutMs;
                    byte[] q = BuildQuery(name, 1, unicast ? (ushort)0x8001 : (ushort)1);
                    udp.Send(q, q.Length, server, port);

                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                    while (DateTime.UtcNow < deadline)
                    {
                        try
                        {
                            byte[] r = udp.Receive(ref ep);
                            List<string> ips = ParseDnsAnswer(r);
                            if (ips.Count > 0) { result.AddRange(ips); break; }
                        }
                        catch { break; }
                    }
                }
            }
            catch { }
            return result;
        }

        private static List<string> DnsQuery(string name)
        {
            var result = new List<string>();
            foreach (string server in GetDnsServers())
            {
                result.AddRange(UdpQuery(server, 53, name, false, 1200));
                if (result.Count > 0) break;
            }
            return result;
        }

        private static List<string> LlmnrQuery(string name)
        {
            return UdpQuery("224.0.0.252", 5355, name, true, 700);
        }

        private static List<string> MdnsQuery(string name)
        {
            return MdnsQuery(name, 900);
        }

        private static List<string> MdnsQuery(string name, int timeoutMs)
        {
            var ips = UdpQuery("224.0.0.251", 5353, name, true, timeoutMs);
            if (ips.Count > 0) return ips;
            return MdnsMulticast(name, timeoutMs);
        }

        private static List<string> MdnsMulticast(string name)
        {
            return MdnsMulticast(name, 900);
        }

        private static List<string> MdnsMulticast(string name, int timeoutMs)
        {
            var result = new List<string>();
            try
            {
                using (var udp = new UdpClient())
                {
                    udp.ExclusiveAddressUse = false;
                    udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                    udp.Client.Bind(new IPEndPoint(IPAddress.Any, 5353));

                    foreach (string ip in LocalIPv4s())
                    {
                        try { udp.JoinMulticastGroup(IPAddress.Parse("224.0.0.251"), IPAddress.Parse(ip)); }
                        catch { }
                    }

                    byte[] q = BuildQuery(name, 1, 1);
                    udp.Send(q, q.Length, "224.0.0.251", 5353);
                    udp.Client.ReceiveTimeout = timeoutMs;

                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                    while (DateTime.UtcNow < deadline)
                    {
                        try
                        {
                            byte[] r = udp.Receive(ref ep);
                            List<string> ips = ParseDnsAnswer(r);
                            if (ips.Count > 0) { result.AddRange(ips); break; }
                        }
                        catch { break; }
                    }
                }
            }
            catch { }
            return result;
        }

        // ---------------- 计划任务 ----------------
        public static string TaskStatus()
        {
            var sb = new StringBuilder();
            try
            {
                Type t = Type.GetTypeFromProgID("Schedule.Service");
                if (t == null) return "EXISTS=0";
                dynamic svc = Activator.CreateInstance(t);
                svc.Connect();
                dynamic root = svc.GetFolder("\\");
                dynamic task;
                try { task = root.GetTask("RemoteHostsManager"); }
                catch { return "EXISTS=0"; }

                sb.AppendLine("EXISTS=1");

                bool enabled = false;
                int state = 0;
                try { enabled = Convert.ToBoolean(task.Enabled); } catch { }
                try { state = Convert.ToInt32(task.State); } catch { }
                string stateName = !enabled ? "Disabled" : (state == 4 ? "Running" : "Ready");
                sb.AppendLine("STATE=" + stateName);

                string xml = "";
                try { xml = Convert.ToString(task.Xml); } catch { }
                var classes = new List<string>();
                if (xml.IndexOf("<BootTrigger", StringComparison.OrdinalIgnoreCase) >= 0) classes.Add("MSFT_TaskBootTrigger");
                if (xml.IndexOf("<LogonTrigger", StringComparison.OrdinalIgnoreCase) >= 0) classes.Add("MSFT_TaskLogonTrigger");
                if (xml.IndexOf("<TimeTrigger", StringComparison.OrdinalIgnoreCase) >= 0) classes.Add("MSFT_TaskTimeTrigger");
                if (xml.IndexOf("<EventTrigger", StringComparison.OrdinalIgnoreCase) >= 0) classes.Add("MSFT_TaskEventTrigger");
                sb.AppendLine("CLASSES=" + string.Join(",", classes.ToArray()));
                sb.AppendLine("TRIGGERS=" + classes.Count);

                Match mi = Regex.Match(xml, @"<Interval>\s*(PT\d+(?:H|M|S))\s*</Interval>", RegexOptions.IgnoreCase);
                sb.AppendLine("INTERVAL=" + (mi.Success ? mi.Groups[1].Value : ""));

                Match me = Regex.Match(xml, @"<Exec>\s*<Command>([^<]*)</Command>\s*<Arguments>([^<]*)</Arguments>",
                    RegexOptions.IgnoreCase | RegexOptions.Singleline);
                sb.AppendLine("EXEC=" + (me.Success ? me.Groups[1].Value : ""));
                sb.AppendLine("ARGS=" + (me.Success ? me.Groups[2].Value : ""));

                try
                {
                    DateTime last = Convert.ToDateTime(task.LastRunTime);
                    sb.AppendLine("LAST_RUN=" + (last.Year < 1900 ? "" : last.ToString("yyyy-MM-dd HH:mm:ss")));
                }
                catch { sb.AppendLine("LAST_RUN="); }

                try { sb.AppendLine("LAST_RESULT=" + Convert.ToString(task.LastTaskResult)); }
                catch { sb.AppendLine("LAST_RESULT="); }

                try
                {
                    DateTime next = Convert.ToDateTime(task.NextRunTime);
                    sb.AppendLine("NEXT_RUN=" + (next.Year < 1900 ? "" : next.ToString("yyyy-MM-dd HH:mm:ss")));
                }
                catch { sb.AppendLine("NEXT_RUN="); }
            }
            catch (Exception ex)
            {
                Log("读取计划任务状态失败：" + ex.Message);
                return "EXISTS=0";
            }
            return sb.ToString();
        }

        public static int UnregisterTask()
        {
            try
            {
                Type svcType = Type.GetTypeFromProgID("Schedule.Service");
                if (svcType == null) return 1;
                dynamic svc = Activator.CreateInstance(svcType);
                svc.Connect();
                dynamic root = svc.GetFolder("\\");
                try { root.DeleteTask("RemoteHostsManager", 0); }
                catch { return 0; }   // 任务本来就不存在
                Log("计划任务已删除");
                return 0;
            }
            catch (Exception ex)
            {
                Log("删除计划任务失败：" + ex.Message);
                return 1;
            }
        }

        public static void SetTaskEnabled(bool enabled)
        {
            Type t = Type.GetTypeFromProgID("Schedule.Service");
            if (t == null) return;
            dynamic svc = Activator.CreateInstance(t);
            svc.Connect();
            dynamic root = svc.GetFolder("\\");
            dynamic task = root.GetTask("RemoteHostsManager");
            task.Enabled = enabled;
        }

        public static int RegisterTask(string args)
        {
            try
            {
                string exe = ArgValue(args, "ExePath");
                int interval = ParseInt(ArgValue(args, "IntervalHours"), 2);
                bool boot = ArgValue(args, "Boot") == "1";
                bool logon = ArgValue(args, "Logon") == "1";
                bool network = ArgValue(args, "Network") == "1";

                if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
                {
                    LastMessage = "EXE_NOT_FOUND";
                    return 1;
                }
                if (!boot && !logon && !network && interval <= 0)
                {
                    LastMessage = "NO_TRIGGERS";
                    return 2;
                }

                string identity = WindowsIdentity.GetCurrent().Name;

                // 用 Task Scheduler COM 直接注册（与 light 版 Register-ScheduledTask 同一底层路径），
                // 避免 schtasks /Create /XML 在 XML 细节上的兼容问题；CREATE_OR_UPDATE 失败不会删掉旧任务。
                Type svcType = Type.GetTypeFromProgID("Schedule.Service");
                if (svcType == null) { LastMessage = "NO_SCHEDULE_SERVICE"; Log("注册计划任务失败：找不到 Schedule.Service"); return 1; }

                dynamic svc = Activator.CreateInstance(svcType);
                svc.Connect();
                dynamic root = svc.GetFolder("\\");
                dynamic def = svc.NewTask(0);

                def.RegistrationInfo.Description = "Remote Hosts Manager：自动解析局域网远程设备并更新 hosts";
                def.Settings.MultipleInstances = 2;              // IgnoreNew
                def.Settings.DisallowStartIfOnBatteries = false;
                def.Settings.StopIfGoingOnBatteries = false;
                def.Settings.StartWhenAvailable = true;
                def.Settings.ExecutionTimeLimit = "PT1H";
                def.Settings.Hidden = true;
                def.Settings.Enabled = true;

                if (boot)
                {
                    dynamic tr = def.Triggers.Create(8);         // TASK_TRIGGER_BOOT
                    tr.Enabled = true;
                    tr.Delay = "PT30S";
                }
                if (logon)
                {
                    dynamic tr = def.Triggers.Create(9);         // TASK_TRIGGER_LOGON
                    tr.Enabled = true;
                    tr.UserId = identity;
                    tr.Delay = "PT30S";
                }
                if (interval > 0)
                {
                    dynamic tr = def.Triggers.Create(1);         // TASK_TRIGGER_TIME
                    tr.Enabled = true;
                    tr.StartBoundary = DateTime.Now.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ss");
                    tr.Repetition.Interval = "PT" + interval + "H";
                    tr.Repetition.Duration = "P3650D";
                    tr.Repetition.StopAtDurationEnd = false;
                }
                if (network)
                {
                    dynamic tr = def.Triggers.Create(0);         // TASK_TRIGGER_EVENT
                    tr.Enabled = true;
                    tr.Subscription = "<QueryList><Query Id=\"0\" Path=\"Microsoft-Windows-NetworkProfile/Operational\"><Select Path=\"Microsoft-Windows-NetworkProfile/Operational\">*[System[EventID=10000]]</Select></Query></QueryList>";
                    tr.Delay = "PT20S";
                }

                dynamic action = def.Actions.Create(0);          // TASK_ACTION_EXEC
                action.Path = exe;
                action.Arguments = "--task";

                def.Principal.UserId = identity;
                def.Principal.LogonType = 3;                     // TASK_LOGON_INTERACTIVE_TOKEN
                def.Principal.RunLevel = 1;                      // TASK_RUNLEVEL_HIGHEST

                root.RegisterTaskDefinition("RemoteHostsManager", def, 6, null, null, 3); // CREATE_OR_UPDATE
                LastMessage = "TASK_STATE=Ready";
                Log("计划任务已注册：" + exe);
                return 0;
            }
            catch (Exception ex)
            {
                LastMessage = "REGISTER_FAILED=" + ex.Message;
                Log("注册计划任务失败：" + ex.Message);
                return 1;
            }
        }

        // ---------------- SSH ----------------
        public static int SshAlias(string args)
        {
            try
            {
                string alias = ArgValue(args, "Alias");
                bool remove = args.IndexOf("-Remove", StringComparison.OrdinalIgnoreCase) >= 0;
                if (string.IsNullOrWhiteSpace(alias)) { LastMessage = "ALIAS_REQUIRED"; return 2; }
                // 防御：别名会直接写进 ~/.ssh/config，只允许安全字符
                if (!Regex.IsMatch(alias, @"^[A-Za-z0-9._-]+$"))
                {
                    LastMessage = "BAD_ALIAS";
                    return 2;
                }

                string cfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "config");
                string dir = Path.GetDirectoryName(cfg);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var lines = File.Exists(cfg) ? new List<string>(File.ReadAllLines(cfg)) : new List<string>();
                string start = "# >>> RemoteHostsManager: " + alias;
                string end = "# <<< RemoteHostsManager: " + alias;

                var outp = new List<string>();
                bool skip = false;
                foreach (string l in lines)
                {
                    if (l == start) { skip = true; continue; }
                    if (l == end) { skip = false; continue; }
                    if (!skip) outp.Add(l);
                }

                if (!remove)
                {
                    string host = ArgValue(args, "HostName");
                    string user = ArgValue(args, "User");
                    if (string.IsNullOrWhiteSpace(host)) { LastMessage = "HOSTNAME_REQUIRED"; return 2; }
                    if (!Regex.IsMatch(host, @"^[A-Za-z0-9._-]+$") ||
                        (!string.IsNullOrWhiteSpace(user) && !Regex.IsMatch(user, @"^[A-Za-z0-9._-]+$")))
                    {
                        LastMessage = "BAD_HOST_OR_USER";
                        return 2;
                    }

                    var block = new List<string> { start, "Host " + alias, "    HostName " + host };
                    if (!string.IsNullOrWhiteSpace(user)) block.Add("    User " + user);
                    block.Add(end);
                    outp.InsertRange(0, block);
                    outp.Insert(block.Count, "");
                }

                File.WriteAllLines(cfg, outp.ToArray(), new UTF8Encoding(false));
                LastMessage = remove ? "REMOVED=" + alias : "OK=" + alias;
                return 0;
            }
            catch (Exception ex)
            {
                LastMessage = "SSH_ALIAS_FAILED=" + ex.Message;
                return 1;
            }
        }

        // ---------------- 详情 ----------------
        public static string Details(string args)
        {
            string target = ArgValue(args, "Target");
            string user = ArgValue(args, "User");
            var sb = new StringBuilder();

            string ip = target;
            if (!IsIp(target))
            {
                var hits = Lookup(target);
                if (hits.Count > 0) ip = hits[0];
            }
            if (string.IsNullOrEmpty(ip)) { sb.AppendLine("ERROR=无法解析目标"); return sb.ToString(); }

            sb.AppendLine("IP=" + ip);

            string mac = "";
            var arp = ReadArp();
            if (arp.ContainsKey(ip)) mac = arp[ip];
            sb.AppendLine("MAC=" + mac);

            var ports = new List<int>();
            long rtt = 0;
            foreach (int p in new int[] { 22, 445, 139, 3389, 5900, 5985, 5986 })
            {
                Stopwatch sw = Stopwatch.StartNew();
                if (PortOpen(ip, p, 400))
                {
                    ports.Add(p);
                    if (rtt == 0) rtt = sw.ElapsedMilliseconds;
                }
                sw.Stop();
            }
            sb.AppendLine("PORTS=" + string.Join(",", ports.Select(x => x.ToString()).ToArray()));
            sb.AppendLine("SERVICES=" + Services(ports));
            sb.AppendLine("RTT=" + (rtt > 0 ? rtt.ToString() : ""));

            string banner = ports.Contains(22) ? SshBanner(ip) : "";
            string rdp = ports.Contains(3389) ? RdpCert(ip) : "";

            string auth, authErr, os, kernel, hostkey;
            ProbeSsh(ip, user, out auth, out authErr, out os, out kernel, out hostkey);

            sb.AppendLine("SSH_BANNER=" + banner);
            sb.AppendLine("HOSTKEY=" + hostkey);
            sb.AppendLine("RDP_CERT=" + rdp);
            sb.AppendLine("SSH_AUTH=" + auth);
            sb.AppendLine("SSH_ERR=" + authErr);
            sb.AppendLine("OS=" + os);
            sb.AppendLine("KERNEL=" + kernel);
            sb.AppendLine("LAST_SEEN=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            return sb.ToString();
        }

        // 通过已有可用密钥执行只读命令，列出设备上的登录用户（root + UID>=1000 且有登录 shell）
        public static List<string> ListSshUsers(string target, string user)
        {
            var users = new List<string>();
            if (string.IsNullOrWhiteSpace(target) || string.IsNullOrWhiteSpace(user)) return users;

            string tmp = Path.Combine(Path.GetTempPath(), "rh_kh_" + Guid.NewGuid().ToString("N"));
            string remote = "awk -F: '($3==0 || ($3>=1000 && $3<65534)) && $7 !~ /(nologin|false)$/ {print $1}' /etc/passwd";
            string sshArgs = "-o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=accept-new "
                           + "-o UserKnownHostsFile=\"" + tmp + "\" -o NumberOfPasswordPrompts=0 -o LogLevel=ERROR \""
                           + user + "@" + target + "\" \"" + remote + "\"";

            try
            {
                var psi = new ProcessStartInfo("ssh.exe", sshArgs);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    if (p.ExitCode != 0) return users;

                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string line in output.Split('\n'))
                    {
                        string name = line.Trim();
                        if (name.Length == 0 || name.Length > 32) continue;
                        if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9._-]*$")) continue;
                        if (seen.Add(name)) users.Add(name);
                    }
                }
            }
            catch { }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
            return users;
        }

        // ---------------- 发现 ----------------
        private static readonly int[] ProbePorts = { 22, 445, 139, 3389, 5900, 5985, 5986 };
        private const int ScanPortTimeoutMs = 400;
        private static readonly object MdnsLock = new object();

        private static bool ProbePort(string ip, int port)
        {
            if (PortOpen(ip, port, ScanPortTimeoutMs)) return true;

            // SSH/RDP 是核心管理端口，失败后再试一次，避免偶发 SYN 超时导致
            // 刷新时把已存在的 22/3389 误判为关闭；可选端口只试一次以加速。
            if (port != 22 && port != 3389) return false;
            Thread.Sleep(30);
            return PortOpen(ip, port, ScanPortTimeoutMs);
        }

        private static List<int> OpenProbePorts(string ip)
        {
            // 端口并行探测：关闭的端口要等超时+重试，串行会让一台手机拖慢整个扫描
            var open = new ConcurrentBag<int>();
            Parallel.ForEach(ProbePorts,
                new ParallelOptions { MaxDegreeOfParallelism = ProbePorts.Length },
                p => { if (ProbePort(ip, p)) open.Add(p); });
            return open.OrderBy(x => x).ToList();
        }

        // 向本机各网段的 /24 发一个空 UDP 包，触发 ARP/邻居表填充
        private static void PrimeArp(List<string> self)
        {
            var nets = new List<string>();
            foreach (string ip in self)
            {
                int i = ip.LastIndexOf('.');
                if (i > 0)
                {
                    string n = ip.Substring(0, i);
                    if (!nets.Contains(n)) nets.Add(n);
                }
            }

            // 复用同一个 UDP socket，避免每个 IP 新建/销毁 socket（这是扫描慢的主因之一）
            try
            {
                using (var u = new UdpClient())
                {
                    byte[] payload = new byte[] { 0 };
                    foreach (string net in nets)
                    {
                        for (int i = 1; i <= 254; i++)
                        {
                            string t = net + "." + i;
                            if (self.Contains(t)) continue;
                            try { u.Send(payload, 1, t, 9); } catch { }
                        }
                    }
                }
            }
            catch { }
            Thread.Sleep(500);
        }

        private static bool SkipArpHost(string ip, string mac, List<string> self)
        {
            if (self.Contains(ip)) return true;
            if (ip.StartsWith("224.") || ip.StartsWith("239.") || ip.StartsWith("255.")) return true;
            if (ip.StartsWith("127.") || ip.StartsWith("0.")) return true;
            if (ip.StartsWith("169.254.") || ip.StartsWith("198.18.")) return true;
            if (ip.EndsWith(".255") || ip.EndsWith(".0")) return true;       // 广播/网络地址
            if (string.Equals(mac, "FF-FF-FF-FF-FF-FF", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static void ResolveNames(string ip, out string name, out string fqdn)
        {
            name = NbtName(ip);
            fqdn = "";
            if (!string.IsNullOrEmpty(name))
            {
                string cand = name.ToLowerInvariant() + ".local";
                // MdnsMulticast 会绑定 5353；并发扫描时串行化，避免互相抢端口
                lock (MdnsLock)
                {
                    // 扫描取名只等 350ms，避免每台设备被 mDNS 拖住近 2 秒
                    if (MdnsQuery(cand, 350).Any(x => x == ip)) fqdn = cand;
                }
            }
            if (string.IsNullOrEmpty(fqdn))
            {
                string rev = ReverseDns(ip, 1200);
                if (!string.IsNullOrEmpty(rev))
                {
                    fqdn = rev;
                    if (string.IsNullOrEmpty(name)) name = rev.Split('.')[0];
                }
            }
            if (string.IsNullOrEmpty(name)) name = "设备 " + ip;
        }

        // 反向 DNS 限时：手机/无 PTR 的设备可能让系统 DNS 等 5~7 秒
        private static string ReverseDns(string ip, int timeoutMs)
        {
            try
            {
                Task<string> task = Task.Run(delegate
                {
                    try
                    {
                        IPHostEntry h = Dns.GetHostEntry(ip);
                        return h == null ? "" : h.HostName;
                    }
                    catch { return ""; }
                });
                if (task.Wait(timeoutMs)) return task.Result ?? "";
            }
            catch { }
            return "";
        }

        private static string IpSortKey(string ip)
        {
            IPAddress a;
            if (IPAddress.TryParse(ip, out a))
            {
                byte[] b = a.GetAddressBytes();
                if (b.Length == 4)
                    return string.Format("{0:D3}.{1:D3}.{2:D3}.{3:D3}", b[0], b[1], b[2], b[3]);
            }
            return ip ?? "";
        }

        // 常规扫描：只返回至少开放一个远程管理端口的设备
        public static string DiscoverLines()
        {
            return DiscoverLines(null);
        }

        public static string DiscoverLines(IProgress<string> progress)
        {
            var self = LocalIPv4s();
            PrimeArp(self);

            var arp = ReadArp();
            var results = new ConcurrentBag<string>();

            Parallel.ForEach(arp, new ParallelOptions { MaxDegreeOfParallelism = 24 }, kv =>
            {
                string ip = kv.Key;
                string mac = kv.Value;
                if (SkipArpHost(ip, mac, self)) return;

                var ports = OpenProbePorts(ip);
                if (ports.Count == 0) return;

                string name, fqdn;
                ResolveNames(ip, out name, out fqdn);

                string line = name + "\t" + fqdn + "\t" + ip + "\t" +
                    string.Join(",", ports.Select(x => x.ToString()).ToArray()) + "\t" + mac;
                results.Add(line);
                if (progress != null)
                {
                    try { progress.Report(line); } catch { }
                }
            });

            return string.Join("\r\n", results.OrderBy(l => IpSortKey(l.Split('\t')[2])).ToArray());
        }

        // 设备清单：只读 ARP/邻居表，包含没有任何管理端口的设备（手机/平板等）。
        // 输出：name \t fqdn \t ip \t ports \t mac \t sshBanner
        public static string InventoryLines()
        {
            return InventoryLines(null);
        }

        public static string InventoryLines(IProgress<string> progress)
        {
            var self = LocalIPv4s();
            PrimeArp(self);

            var arp = ReadArp();
            var results = new ConcurrentBag<string>();

            Parallel.ForEach(arp, new ParallelOptions { MaxDegreeOfParallelism = 24 }, kv =>
            {
                string ip = kv.Key;
                string mac = kv.Value;
                if (SkipArpHost(ip, mac, self)) return;

                var ports = OpenProbePorts(ip);

                string name, fqdn;
                ResolveNames(ip, out name, out fqdn);
                string banner = ports.Contains(22) ? SshBanner(ip) : "";

                string line = name + "\t" + fqdn + "\t" + ip + "\t" +
                    string.Join(",", ports.Select(x => x.ToString()).ToArray()) + "\t" + mac + "\t" + banner;
                results.Add(line);
                if (progress != null)
                {
                    try { progress.Report(line); } catch { }
                }
            });

            return string.Join("\r\n", results.OrderBy(l => IpSortKey(l.Split('\t')[2])).ToArray());
        }

        // ---------------- 通用 ----------------
        private static string ArgValue(string args, string name)
        {
            if (string.IsNullOrEmpty(args)) return "";
            Match m = Regex.Match(args, "-" + Regex.Escape(name) + "\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value;
            m = Regex.Match(args, "-" + Regex.Escape(name) + "\\s+(\\S+)", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : "";
        }

        private static int ParseInt(string s, int def)
        {
            int n;
            return int.TryParse(s, out n) ? n : def;
        }

        private static string XmlEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                    .Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        private static bool IsIp(string s)
        {
            IPAddress a;
            return !string.IsNullOrEmpty(s) && IPAddress.TryParse(s, out a)
                && a.AddressFamily == AddressFamily.InterNetwork;
        }

        private static List<string> SplitNames(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (string p in Regex.Split(text, @"[,;\s]+"))
            {
                string s = p.Trim();
                if (s.Length > 0) list.Add(s);
            }
            return list;
        }

        private static int RunProcess(string file, string args, int timeoutMs)
        {
            try
            {
                var psi = new ProcessStartInfo(file, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                using (Process p = Process.Start(psi))
                {
                    p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        return -1;
                    }
                    return p.ExitCode;
                }
            }
            catch { return -1; }
        }

        private static bool PortOpen(string ip, int port, int timeoutMs)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    IAsyncResult ar = c.BeginConnect(ip, port, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(timeoutMs))
                    {
                        c.EndConnect(ar);
                        return true;
                    }
                    return false;
                }
            }
            catch { return false; }
        }

        private static Dictionary<string, string> ReadArp()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var psi = new ProcessStartInfo("arp.exe", "-a");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    p.WaitForExit();
                    foreach (string line in o.Split('\n'))
                    {
                        Match m = Regex.Match(line,
                            @"^\s*(\d+\.\d+\.\d+\.\d+)\s+([0-9A-Fa-f]{2}(?:-[0-9A-Fa-f]{2}){5})\s");
                        if (m.Success) map[m.Groups[1].Value] = m.Groups[2].Value.ToUpperInvariant();
                    }
                }
            }
            catch { }
            return map;
        }

        // 直接发 NetBIOS 名称查询（NBSTAT, UDP 137）。
        // nbtstat.exe 在部分机器上要等 9~13 秒，这里 500ms 超时，失败就交给反向 DNS。
        private static string NbtName(string ip)
        {
            try
            {
                byte[] query = BuildNbstatQuery();
                using (var udp = new UdpClient())
                {
                    udp.Client.ReceiveTimeout = 500;
                    udp.Send(query, query.Length, ip, 137);

                    var ep = new IPEndPoint(IPAddress.Any, 0);
                    try
                    {
                        byte[] resp = udp.Receive(ref ep);
                        return ParseNbstat(resp);
                    }
                    catch { }
                }
            }
            catch { }
            return "";
        }

        private static byte[] BuildNbstatQuery()
        {
            byte[] q = new byte[50];
            int tid = Environment.TickCount & 0xFFFF;
            q[0] = (byte)(tid >> 8);
            q[1] = (byte)tid;
            q[5] = 1;                      // QDCOUNT = 1
            q[12] = 32;                    // 编码后的 NetBIOS 名长度

            byte[] raw = new byte[16];
            raw[0] = (byte)'*';            // 通配：查询该节点的所有名称
            int p = 13;
            foreach (byte b in raw)
            {
                q[p++] = (byte)('A' + ((b >> 4) & 0x0F));
                q[p++] = (byte)('A' + (b & 0x0F));
            }
            q[p++] = 0;                    // 根标签
            q[p++] = 0x00; q[p++] = 0x21;  // QTYPE = NBSTAT
            q[p++] = 0x00; q[p++] = 0x01;  // QCLASS = IN
            return q;
        }

        private static string ParseNbstat(byte[] resp)
        {
            if (resp == null || resp.Length < 12) return "";
            int flags = (resp[2] << 8) | resp[3];
            if ((flags & 0x8000) == 0) return ""; // 不是响应

            int qd = (resp[4] << 8) | resp[5];
            int an = (resp[6] << 8) | resp[7];
            int pos = 12;

            for (int i = 0; i < qd; i++)
            {
                pos = SkipDnsName(resp, pos) + 4;
                if (pos > resp.Length) return "";
            }

            for (int i = 0; i < an; i++)
            {
                pos = SkipDnsName(resp, pos);
                if (pos + 10 > resp.Length) return "";
                int type = (resp[pos] << 8) | resp[pos + 1]; pos += 2;
                pos += 2;                 // class
                pos += 4;                 // ttl
                int rdlen = (resp[pos] << 8) | resp[pos + 1]; pos += 2;
                if (pos + rdlen > resp.Length) return "";

                if (type == 0x0021 && rdlen >= 1)
                {
                    int count = resp[pos];
                    int q = pos + 1;
                    for (int n = 0; n < count && q + 17 < resp.Length; n++)
                    {
                        string name = Encoding.ASCII.GetString(resp, q, 15).TrimEnd(' ', '\0');
                        int suffix = resp[q + 15];
                        int nflags = (resp[q + 16] << 8) | resp[q + 17];
                        if (suffix == 0 && (nflags & 0x8000) == 0 && name.Length > 0)
                            return name;
                        q += 18;
                    }
                }
                pos += rdlen;
            }
            return "";
        }

        private static string SshBanner(string ip)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    c.Connect(ip, 22);
                    c.ReceiveTimeout = 2500;
                    NetworkStream s = c.GetStream();
                    byte[] buf = new byte[256];
                    int n = s.Read(buf, 0, buf.Length);
                    if (n > 0)
                    {
                        string text = Encoding.ASCII.GetString(buf, 0, n);
                        return text.Split('\n')[0].Trim();
                    }
                }
            }
            catch { }
            return "";
        }

        private static string RdpCert(string ip)
        {
            try
            {
                using (var tcp = new TcpClient())
                {
                    tcp.Connect(ip, 3389);
                    NetworkStream ns = tcp.GetStream();

                    byte[] req = new byte[]
                    {
                        0x03,0x00,0x00,0x13,0x0e,0xe0,0x00,0x00,0x00,0x00,0x00,
                        0x01,0x00,0x08,0x00,0x03,0x00,0x00,0x00
                    };
                    ns.Write(req, 0, req.Length);
                    ns.Flush();
                    byte[] resp = new byte[19];
                    ns.Read(resp, 0, 19);

                    var cb = new RemoteCertificateValidationCallback(delegate { return true; });
                    using (var ssl = new SslStream(ns, false, cb))
                    {
                        ssl.AuthenticateAsClient(ip);
                        if (ssl.RemoteCertificate != null) return ssl.RemoteCertificate.Subject;
                    }
                }
            }
            catch { }
            return "";
        }

        // 只做一次密钥认证探测，供扫描用户后更新状态
        public static string ProbeAuth(string target, string user, out string error, out string os, out string kernel)
        {
            string hostkey, auth;
            ProbeSsh(target, user, out auth, out error, out os, out kernel, out hostkey);
            return auth;
        }

        private static void ProbeSsh(string ip, string user,
            out string auth, out string authErr, out string os, out string kernel, out string hostkey)
        {
            auth = ""; authErr = ""; os = ""; kernel = ""; hostkey = "";

            string sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
            bool hasKey = false;
            try
            {
                if (Directory.Exists(sshDir))
                {
                    foreach (string f in Directory.GetFiles(sshDir, "id_*"))
                    {
                        if (!f.EndsWith(".pub", StringComparison.OrdinalIgnoreCase)) { hasKey = true; break; }
                    }
                }
            }
            catch { }

            if (!hasKey) { auth = "nokey"; authErr = "本机没有 SSH 私钥"; return; }
            if (string.IsNullOrWhiteSpace(user)) { auth = "nouser"; authErr = "设备没有配置 SSH 用户"; return; }

            string tmp = Path.Combine(Path.GetTempPath(), "rh_kh_" + Guid.NewGuid().ToString("N"));
            string remote = "echo RH_OK; cat /etc/os-release 2>/dev/null | grep '^PRETTY_NAME='; uname -r";
            string sshArgs = "-o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=accept-new "
                           + "-o UserKnownHostsFile=\"" + tmp + "\" -o NumberOfPasswordPrompts=0 -o LogLevel=ERROR \""
                           + user + "@" + ip + "\" \"" + remote + "\"";

            try
            {
                var psi = new ProcessStartInfo("ssh.exe", sshArgs);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit();
                    string all = o + "\n" + e;

                    if (p.ExitCode == 0 && o.IndexOf("RH_OK", StringComparison.Ordinal) >= 0)
                    {
                        auth = "ok";
                        foreach (string line in o.Split('\n'))
                        {
                            if (line.StartsWith("PRETTY_NAME=", StringComparison.Ordinal))
                                os = line.Substring("PRETTY_NAME=".Length).Trim().Trim('"');
                        }
                        var kl = new List<string>();
                        foreach (string line in o.Split('\n'))
                        {
                            string t = line.Trim();
                            if (t.Length == 0 || t == "RH_OK" || t.StartsWith("PRETTY_NAME=")) continue;
                            kl.Add(t);
                        }
                        if (kl.Count > 0) kernel = kl[kl.Count - 1];
                    }
                    else if (all.IndexOf("Permission denied (publickey", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        auth = "denied"; authErr = "密钥未被设备授权";
                    }
                    else if (all.IndexOf("Connection refused", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        auth = "refused"; authErr = "连接被拒绝";
                    }
                    else if (all.IndexOf("timed out", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             all.IndexOf("Timeout", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        auth = "timeout"; authErr = "连接超时";
                    }
                    else
                    {
                        auth = "fail";
                        foreach (string line in all.Split('\n'))
                        {
                            if (line.Trim().Length > 0) { authErr = line.Trim(); break; }
                        }
                    }
                }
            }
            catch { auth = "fail"; authErr = "ssh 启动失败"; }

            try
            {
                if (File.Exists(tmp))
                {
                    string first = File.ReadAllLines(tmp).FirstOrDefault();
                    if (!string.IsNullOrEmpty(first))
                    {
                        string[] parts = first.Split(new char[] { ' ' }, 3);
                        if (parts.Length >= 3)
                        {
                            byte[] blob = Convert.FromBase64String(parts[2]);
                            byte[] hash = SHA256.Create().ComputeHash(blob);
                            hostkey = parts[1] + " SHA256:" + Convert.ToBase64String(hash).TrimEnd('=');
                        }
                    }
                    File.Delete(tmp);
                }
            }
            catch { }
        }

        private static string Services(List<int> ports)
        {
            var names = new List<string>();
            foreach (int p in ports)
            {
                switch (p)
                {
                    case 22: names.Add("SSH"); break;
                    case 139: names.Add("NetBIOS"); break;
                    case 445: names.Add("SMB"); break;
                    case 3389: names.Add("RDP"); break;
                    case 5900: names.Add("VNC"); break;
                    case 5985: names.Add("WinRM"); break;
                    case 5986: names.Add("WinRM-TLS"); break;
                }
            }
            return string.Join(",", names.ToArray());
        }
    }
}
