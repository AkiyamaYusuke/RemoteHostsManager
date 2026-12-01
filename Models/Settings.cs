using System;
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

namespace RemoteHosts
{

    internal class Settings
    {
        public int IntervalHours = 2;
        public bool Boot = true;
        public bool Logon = true;
        public bool Network = true;
        // light / dark / system
        public string Theme = "system";

        public static Settings Load()
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(AppPaths.SettingsFile)) return s;
                foreach (string line in File.ReadAllLines(AppPaths.SettingsFile))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0) continue;
                    string k = line.Substring(0, i).Trim().ToLowerInvariant();
                    string v = line.Substring(i + 1).Trim();
                    if (k == "intervalhours") { int n; if (int.TryParse(v, out n)) s.IntervalHours = n; }
                    else if (k == "boot") s.Boot = v == "1";
                    else if (k == "logon") s.Logon = v == "1";
                    else if (k == "network") s.Network = v == "1";
                    else if (k == "theme") s.Theme = ThemeManager.Normalize(v);
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.DataDir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("IntervalHours=" + IntervalHours);
                sb.AppendLine("Boot=" + (Boot ? 1 : 0));
                sb.AppendLine("Logon=" + (Logon ? 1 : 0));
                sb.AppendLine("Network=" + (Network ? 1 : 0));
                sb.AppendLine("Theme=" + ThemeManager.Normalize(Theme));
                File.WriteAllText(AppPaths.SettingsFile, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public bool HasAnyTrigger()
        {
            return Boot || Logon || Network || IntervalHours > 0;
        }
    }

    // ============================================================
    // 原生引擎：hosts 更新、名称解析、任务管理、SSH、发现、详情
    // 不依赖 PowerShell
    // ============================================================
}
