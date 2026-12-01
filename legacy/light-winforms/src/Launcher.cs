using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

// ============================================================
// RemoteHostsManager.exe
//
// 双击：UAC -> 设备管理界面
// 计划任务：RemoteHostsManager.exe --task -> 静默更新所有启用设备的 hosts
//
// 单文件自包含：更新 / 注册 / 状态 / 扫描 / SSH 别名 脚本与图标都内嵌。
// 运行时释放到 %LOCALAPPDATA%\RemoteHostsManager\
// ============================================================

namespace RemoteHosts
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool taskMode = false;
            foreach (string a in args)
            {
                if (string.Equals(a, "--task", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(a, "/task", StringComparison.OrdinalIgnoreCase))
                {
                    taskMode = true;
                }
            }

            if (taskMode)
            {
                Environment.ExitCode = AppPaths.RunUpdateSilent();
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show("发生未处理的错误：\r\n" + e.Exception.Message,
                    "Remote Hosts Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            Application.Run(new MainForm());
        }
    }

    internal static class AppPaths
    {
        public static string DataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RemoteHostsManager");
            }
        }

        public static string UpdatePs1   { get { return Path.Combine(DataDir, "update-hosts.ps1"); } }
        public static string RegisterPs1 { get { return Path.Combine(DataDir, "register-task.ps1"); } }
        public static string StatusPs1   { get { return Path.Combine(DataDir, "status.ps1"); } }
        public static string DiscoverPs1 { get { return Path.Combine(DataDir, "discover.ps1"); } }
        public static string SshAliasPs1 { get { return Path.Combine(DataDir, "ssh-alias.ps1"); } }
        public static string DetailsPs1  { get { return Path.Combine(DataDir, "details.ps1"); } }
        public static string DevicesPath { get { return Path.Combine(DataDir, "devices.tsv"); } }
        public static string SettingsFile { get { return Path.Combine(DataDir, "settings.ini"); } }
        // 日志跟着 exe 走：dist 里的 exe -> dist\logs；部署副本 -> 其所在目录\logs
        public static string LogDir
        {
            get { return Path.Combine(Path.GetDirectoryName(ExePath), "logs"); }
        }
        public static string LogPath    { get { return Path.Combine(LogDir, "update-hosts.log"); } }
        public static string UpdateArgs { get { return " -LogPath \"" + LogPath + "\""; } }
        public static string ExePath     { get { return Assembly.GetExecutingAssembly().Location; } }

        public static string HostsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    "System32\\drivers\\etc\\hosts");
            }
        }

        public static string SshConfigPath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh\\config"); }
        }

        public static void EnsureExtracted()
        {
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(LogDir);
            UTF8Encoding utf8Bom = new UTF8Encoding(true);
            File.WriteAllText(UpdatePs1, ReadResource("update-hosts.ps1"), utf8Bom);
            File.WriteAllText(RegisterPs1, ReadResource("register-task.ps1"), utf8Bom);
            File.WriteAllText(StatusPs1, ReadResource("status.ps1"), utf8Bom);
            File.WriteAllText(DiscoverPs1, ReadResource("discover.ps1"), utf8Bom);
            File.WriteAllText(SshAliasPs1, ReadResource("ssh-alias.ps1"), utf8Bom);
            File.WriteAllText(DetailsPs1, ReadResource("details.ps1"), utf8Bom);
        }

        public static int RunUpdateSilent()
        {
            try
            {
                EnsureExtracted();
                int code;
                RunScript("update-hosts.ps1", UpdateArgs, out code);
                return code;
            }
            catch { return 1; }
        }

        public static string RunScript(string fileName, string extraArgs, out int code)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "powershell.exe";
            psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \""
                            + Path.Combine(DataDir, fileName) + "\"" + extraArgs;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                p.WaitForExit();
                code = p.ExitCode;
                return (o + e).Trim();
            }
        }

        public static string RunCommand(string command)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = "powershell.exe";
            psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"" + command + "\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;

            using (Process p = Process.Start(psi))
            {
                string o = p.StandardOutput.ReadToEnd();
                string e = p.StandardError.ReadToEnd();
                p.WaitForExit();
                return (o + e).Trim();
            }
        }

        public static Icon LoadIcon(int size)
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("app.ico"))
                {
                    if (s == null) return null;
                    return new Icon(s, size, size);
                }
            }
            catch { return null; }
        }

        private static string ReadResource(string name)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null) throw new Exception("内置资源缺失：" + name);
                using (StreamReader r = new StreamReader(s, Encoding.UTF8, true))
                {
                    return r.ReadToEnd();
                }
            }
        }
    }

    internal class Device
    {
        public bool Enabled = true;
        public string Name = "";
        public string Hostname = "";
        public string Alias = "";
        public string User = "";
        public string LastIp = "";
        public string LastResult = "";
        public string Extra = "";
        public string Mac = "";
        public string Services = "";
        public string Rtt = "";
        public string SshBanner = "";
        public string HostKey = "";
        public string RdpCert = "";
        public string LastSeen = "";
        public string SshAuth = "";
        public string SshErr = "";
        public string Os = "";
        public string Kernel = "";
    }

    internal class DeviceStore
    {
        public List<Device> Devices = new List<Device>();

        public static DeviceStore Load()
        {
            DeviceStore s = new DeviceStore();
            try
            {
                if (!File.Exists(AppPaths.DevicesPath)) return s;
                string[] lines = File.ReadAllLines(AppPaths.DevicesPath);
                for (int i = 1; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    string[] p = lines[i].Split('\t');
                    Device d = new Device();
                    d.Name       = U(GetAt(p, 0));
                    d.Hostname   = U(GetAt(p, 1));
                    d.Alias      = U(GetAt(p, 2));
                    d.User       = U(GetAt(p, 3));
                    string en    = U(GetAt(p, 4));
                    d.Enabled    = en == "1" || en.Equals("true", StringComparison.OrdinalIgnoreCase);
                    d.LastIp     = U(GetAt(p, 5));
                    d.LastResult = U(GetAt(p, 6));
                    d.Extra      = NormalizeExtra(U(GetAt(p, 7)));
                    d.Mac        = U(GetAt(p, 8));
                    d.Services   = U(GetAt(p, 9));
                    d.Rtt        = U(GetAt(p, 10));
                    d.SshBanner  = U(GetAt(p, 11));
                    d.HostKey    = U(GetAt(p, 12));
                    d.RdpCert    = U(GetAt(p, 13));
                    d.LastSeen   = U(GetAt(p, 14));
                    d.SshAuth    = U(GetAt(p, 15));
                    d.SshErr     = U(GetAt(p, 16));
                    d.Os         = U(GetAt(p, 17));
                    d.Kernel     = U(GetAt(p, 18));
                    s.Devices.Add(d);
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
                sb.AppendLine("name\thostname\talias\tuser\tenabled\tlastIp\tlastResult\textra\tmac\tservices\trtt\tsshBanner\thostKey\trdpCert\tlastSeen\tsshAuth\tsshErr\tos\tkernel");
                foreach (Device d in Devices)
                {
                    sb.AppendLine(string.Join("\t", new string[]
                    {
                        S(d.Name), S(d.Hostname), S(d.Alias), S(d.User),
                        d.Enabled ? "1" : "0", S(d.LastIp), S(d.LastResult), S(d.Extra),
                        S(d.Mac), S(d.Services), S(d.Rtt), S(d.SshBanner),
                        S(d.HostKey), S(d.RdpCert), S(d.LastSeen),
                        S(d.SshAuth), S(d.SshErr), S(d.Os), S(d.Kernel)
                    }));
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
                        d.Alias = DeriveAlias(shortName);
                        d.User = Environment.UserName;
                        d.LastIp = ip;
                        d.LastResult = "从 hosts 迁移";
                        Devices.Add(d);
                    }
                }
                if (Devices.Count > 0) Save();
            }
            catch { }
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

    internal class Settings
    {
        public int IntervalHours = 2;
        public bool Boot = true;
        public bool Logon = true;
        public bool Network = true;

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
                File.WriteAllText(AppPaths.SettingsFile, sb.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        public bool HasAnyTrigger()
        {
            return Boot || Logon || Network || IntervalHours > 0;
        }
    }

    internal static class Ui
    {
        public static readonly Color Accent = Color.FromArgb(37, 99, 235);
        public static readonly Color AccentHover = Color.FromArgb(59, 130, 246);
        public static readonly Color AccentPress = Color.FromArgb(29, 78, 216);
        public static readonly Color HeaderFrom = Color.FromArgb(37, 99, 235);
        public static readonly Color HeaderTo = Color.FromArgb(67, 56, 202);
        public static readonly Color PageBg = Color.FromArgb(241, 245, 249);
        public static readonly Color Surface = Color.White;
        public static readonly Color Border = Color.FromArgb(226, 232, 240);
        public static readonly Color TextMain = Color.FromArgb(15, 23, 42);
        public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);
        public static readonly Color Success = Color.FromArgb(22, 163, 74);
        public static readonly Color Warning = Color.FromArgb(217, 119, 6);
        public static readonly Color Danger = Color.FromArgb(220, 38, 38);

        public static readonly Font FontTitle = new Font("Microsoft YaHei UI", 17F, FontStyle.Bold);
        public static readonly Font FontSubtitle = new Font("Microsoft YaHei UI", 9F);
        public static readonly Font FontCardTitle = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);
        public static readonly Font FontKey = new Font("Microsoft YaHei UI", 9F);
        public static readonly Font FontKeyBold = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        public static readonly Font FontValue = new Font("Microsoft YaHei UI", 10F);
        public static readonly Font FontBtn = new Font("Microsoft YaHei UI", 9F);
        public static readonly Font FontMono = new Font("Consolas", 8.5F);
        public static readonly Font FontGlyph = new Font("Segoe MDL2 Assets", 10.5F);
        public static readonly Font FontHint = new Font("Microsoft YaHei UI", 8.5F);

        public static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            if (radius <= 0) { p.AddRectangle(r); return p; }
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }

    internal class CardPanel : Panel
    {
        public int Radius = 12;
        public Color BorderColor = Ui.Border;

        public CardPanel()
        {
            DoubleBuffered = true;
            BackColor = Ui.Surface;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.PageBg);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Ui.RoundRect(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(BackColor)) e.Graphics.FillPath(b, path);
                using (Pen p = new Pen(BorderColor)) e.Graphics.DrawPath(p, path);
            }
        }
    }

    internal class HeaderPanel : Panel
    {
        public HeaderPanel()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush b = new LinearGradientBrush(
                ClientRectangle, Ui.HeaderFrom, Ui.HeaderTo, 20F))
            {
                e.Graphics.FillRectangle(b, ClientRectangle);
            }
            using (SolidBrush glow = new SolidBrush(Color.FromArgb(22, 255, 255, 255)))
            {
                e.Graphics.FillEllipse(glow, Width - 200, -90, 300, 300);
            }

            TextRenderer.DrawText(e.Graphics, "Remote Hosts Manager", Ui.FontTitle,
                new Point(24, 8), Color.White);
            string subtitle = "局域网远程设备 · hosts 自动更新 · SSH 快捷连接";
            try
            {
                AssemblyInformationalVersionAttribute vi =
                    (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                        Assembly.GetExecutingAssembly(), typeof(AssemblyInformationalVersionAttribute));
                if (vi != null && !string.IsNullOrEmpty(vi.InformationalVersion))
                {
                    subtitle += " · " + vi.InformationalVersion;
                }
            }
            catch { }

            TextRenderer.DrawText(e.Graphics, subtitle, Ui.FontSubtitle,
                new Point(25, 40), Color.FromArgb(224, 231, 255));

            Icon ic = AppPaths.LoadIcon(40);
            if (ic != null) e.Graphics.DrawIcon(ic, new Rectangle(Width - 68, 12, 40, 40));
        }
    }

    internal class Badge : Control
    {
        public Color Fill = Ui.TextMuted;
        public int Radius = 13;

        public Badge()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            ForeColor = Color.White;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold);
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.Surface);
            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Ui.RoundRect(r, Radius))
            using (SolidBrush b = new SolidBrush(Fill)) e.Graphics.FillPath(b, path);
            TextRenderer.DrawText(e.Graphics, Text, Font, r, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    internal class RoundButton : Button
    {
        public Color NormalColor = Color.White;
        public Color HoverColor = Color.FromArgb(248, 250, 252);
        public Color PressColor = Color.FromArgb(226, 232, 240);
        public Color BorderColor = Color.FromArgb(203, 213, 225);
        public string Glyph = "";
        public int Radius = 9;

        private bool _hover;
        private bool _press;

        public RoundButton()
        {
            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Font = Ui.FontBtn;
            Cursor = Cursors.Hand;
            ForeColor = Ui.TextMain;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _press = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _press = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _press = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent != null ? Parent.BackColor : Ui.PageBg);
            Color bg = _press ? PressColor : (_hover ? HoverColor : NormalColor);

            Rectangle r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (GraphicsPath path = Ui.RoundRect(r, Radius))
            {
                using (SolidBrush b = new SolidBrush(bg)) e.Graphics.FillPath(b, path);
                if (BorderColor != Color.Transparent)
                {
                    using (Pen p = new Pen(BorderColor)) e.Graphics.DrawPath(p, path);
                }
            }

            if (!string.IsNullOrEmpty(Glyph))
            {
                Size gs = TextRenderer.MeasureText(Glyph, Ui.FontGlyph);
                Size ts = TextRenderer.MeasureText(Text, Font);
                int total = gs.Width + 6 + ts.Width;
                int x = Math.Max(8, (Width - total) / 2);
                TextRenderer.DrawText(e.Graphics, Glyph, Ui.FontGlyph,
                    new Point(x, (Height - gs.Height) / 2), ForeColor);
                TextRenderer.DrawText(e.Graphics, Text, Font,
                    new Point(x + gs.Width + 6, (Height - ts.Height) / 2), ForeColor);
            }
            else
            {
                TextRenderer.DrawText(e.Graphics, Text, Font, r, ForeColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    internal class SettingsDialog : Form
    {
        private ComboBox _cmb;
        private CheckBox _b, _l, _n;

        public int IntervalHours = 2;
        public bool Boot = true, Logon = true, Network = true;

        private static readonly int[] Hours = { 0, 1, 2, 4, 6, 12, 24 };
        private static readonly string[] Texts =
        {
            "关闭定时", "每 1 小时", "每 2 小时", "每 4 小时", "每 6 小时", "每 12 小时", "每 24 小时"
        };

        public SettingsDialog(Settings s)
        {
            Text = "自动更新设置";
            ClientSize = new Size(420, 220);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.PageBg;
            Font = Ui.FontKey;

            Label l1 = new Label();
            l1.Text = "更新间隔";
            l1.SetBounds(24, 28, 80, 22);
            l1.ForeColor = Ui.TextMuted;
            Controls.Add(l1);

            _cmb = new ComboBox();
            _cmb.SetBounds(110, 24, 170, 26);
            _cmb.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmb.Font = Ui.FontValue;
            _cmb.Items.AddRange(Texts);
            int idx = Array.IndexOf(Hours, s.IntervalHours);
            _cmb.SelectedIndex = idx < 0 ? 2 : idx;
            Controls.Add(_cmb);

            _b = new CheckBox();
            _b.Text = "开机时";
            _b.SetBounds(24, 72, 100, 24);
            _b.Checked = s.Boot;
            Controls.Add(_b);

            _l = new CheckBox();
            _l.Text = "登录时";
            _l.SetBounds(140, 72, 100, 24);
            _l.Checked = s.Logon;
            Controls.Add(_l);

            _n = new CheckBox();
            _n.Text = "网络变化时";
            _n.SetBounds(256, 72, 140, 24);
            _n.Checked = s.Network;
            Controls.Add(_n);

            Label hint = new Label();
            hint.Text = "至少保留一个触发条件；点确定后会重建计划任务。";
            hint.SetBounds(24, 108, 370, 20);
            hint.ForeColor = Ui.TextMuted;
            hint.Font = Ui.FontHint;
            Controls.Add(hint);

            Button ok = new Button();
            ok.Text = "确定";
            ok.SetBounds(216, 160, 80, 30);
            ok.DialogResult = DialogResult.OK;
            ok.Click += delegate { Apply(); };
            Controls.Add(ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(306, 160, 80, 30);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = ok;
            CancelButton = cancel;
        }

        private void Apply()
        {
            IntervalHours = Hours[_cmb.SelectedIndex];
            Boot = _b.Checked;
            Logon = _l.Checked;
            Network = _n.Checked;
        }

        public bool HasAnyTrigger()
        {
            return Boot || Logon || Network || IntervalHours > 0;
        }
    }

    internal class DeviceEditDialog : Form
    {
        private TextBox _name, _host, _alias, _user, _extra;
        private CheckBox _enabled;
        private Label _error;
        private Button _ok;
        private Func<string, string, string, List<string>> _validate;

        public string DeviceName, HostName, Alias, UserName, Extra;
        public bool IsEnabled;

        public DeviceEditDialog(Device d, Func<string, string, string, List<string>> validate)
        {
            _validate = validate;
            Text = "编辑设备";
            ClientSize = new Size(470, 420);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.PageBg;
            Font = Ui.FontKey;

            AddLabel("名称", 24, 26);
            _name = AddText(d.Name, 120, 22, 320);

            AddLabel("主机名 / FQDN", 24, 64);
            _host = AddText(d.Hostname, 120, 60, 320);

            AddLabel("Host 名称", 24, 102);
            _alias = AddText(d.Alias, 120, 98, 320);

            AddLabel("SSH 用户", 24, 140);
            _user = AddText(d.User, 120, 136, 320);

            AddLabel("别名", 24, 178);
            _extra = AddText(d.Extra, 120, 174, 320);

            _enabled = new CheckBox();
            _enabled.Text = "启用（参与 hosts 自动更新）";
            _enabled.SetBounds(120, 212, 280, 24);
            _enabled.Checked = d.Enabled;
            Controls.Add(_enabled);

            Button gen = new Button();
            gen.Text = "由名称生成别名";
            gen.SetBounds(120, 246, 150, 28);
            gen.Click += delegate
            {
                string a = DeviceStore.DeriveAlias(_name.Text);
                if (a.Length > 0) _alias.Text = a;
            };
            Controls.Add(gen);

            _error = new Label();
            _error.SetBounds(24, 282, 430, 38);
            _error.ForeColor = Ui.Danger;
            _error.Font = Ui.FontHint;
            Controls.Add(_error);

            Label hint = new Label();
            hint.Text = "Host 名称 = ssh <名称> 用的名字。\r\n"
                      + "别名 = 写进 hosts 的额外名字（逗号或空格分隔），供 RDP / SMB 用短名。\r\n"
                      + "保存后立即写入 hosts，并更新 ~/.ssh/config 顶部受管块。";
            hint.SetBounds(24, 324, 430, 46);
            hint.ForeColor = Ui.TextMuted;
            hint.Font = Ui.FontHint;
            Controls.Add(hint);

            _ok = new Button();
            _ok.Text = "确定";
            _ok.SetBounds(278, 378, 80, 30);
            _ok.DialogResult = DialogResult.OK;
            _ok.Click += delegate { Apply(); };
            Controls.Add(_ok);

            Button cancel = new Button();
            cancel.Text = "取消";
            cancel.SetBounds(366, 378, 80, 30);
            cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(cancel);

            AcceptButton = _ok;
            CancelButton = cancel;

            _host.TextChanged += delegate { ValidateLive(); };
            _alias.TextChanged += delegate { ValidateLive(); };
            _extra.TextChanged += delegate { ValidateLive(); };
            ValidateLive();
        }

        private void ValidateLive()
        {
            if (_validate == null || _error == null || _ok == null) return;

            List<string> msgs = _validate(_host.Text.Trim(), _alias.Text.Trim(), _extra.Text.Trim());
            bool ok = msgs.Count == 0;

            _ok.Enabled = ok;
            _error.Text = ok ? "" : string.Join("\r\n", msgs.ToArray());
            MarkField(_host, msgs);
            MarkField(_alias, msgs);
            MarkField(_extra, msgs);
        }

        private static void MarkField(TextBox t, List<string> msgs)
        {
            string v = t.Text.Trim();
            bool bad = false;
            if (v.Length > 0)
            {
                foreach (string m in msgs)
                {
                    if (m.IndexOf(v, StringComparison.OrdinalIgnoreCase) >= 0) { bad = true; break; }
                }
            }
            t.ForeColor = bad ? Ui.Danger : Ui.TextMain;
            t.BackColor = bad ? Color.FromArgb(254, 226, 226) : Color.White;
        }

        private Label AddLabel(string text, int x, int y)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(x, y, 92, 22);
            l.ForeColor = Ui.TextMuted;
            Controls.Add(l);
            return l;
        }

        private TextBox AddText(string text, int x, int y, int w)
        {
            TextBox t = new TextBox();
            t.Text = text ?? "";
            t.SetBounds(x, y, w, 24);
            t.Font = Ui.FontValue;
            Controls.Add(t);
            return t;
        }

        private void Apply()
        {
            DeviceName = _name.Text.Trim();
            HostName = _host.Text.Trim();
            Alias = _alias.Text.Trim();
            if (Alias.Length == 0) Alias = DeviceStore.DeriveAlias(DeviceName);
            UserName = _user.Text.Trim();
            Extra = _extra.Text.Trim();
            IsEnabled = _enabled.Checked;
        }
    }

    internal class DeviceDetailsDialog : Form
    {
        private Device _d;
        private Func<Device, Dictionary<string, string>> _refresh;
        private TextBox _text;
        private Label _status;

        public DeviceDetailsDialog(Device d, Func<Device, Dictionary<string, string>> refresh)
        {
            _d = d;
            _refresh = refresh;

            Text = "设备详情 - " + d.Name;
            ClientSize = new Size(640, 470);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.PageBg;
            Font = Ui.FontKey;

            _text = new TextBox();
            _text.SetBounds(16, 16, 608, 366);
            _text.Multiline = true;
            _text.ReadOnly = true;
            _text.ScrollBars = ScrollBars.Both;
            _text.WordWrap = false;
            _text.Font = Ui.FontMono;
            _text.BackColor = Color.White;
            Controls.Add(_text);

            _status = new Label();
            _status.SetBounds(16, 388, 420, 20);
            _status.ForeColor = Ui.TextMuted;
            _status.Font = Ui.FontHint;
            Controls.Add(_status);

            Button btnRefresh = new Button();
            btnRefresh.Text = "刷新详情";
            btnRefresh.SetBounds(300, 418, 90, 30);
            btnRefresh.Click += delegate { DoRefresh(); };
            Controls.Add(btnRefresh);

            Button copy = new Button();
            copy.Text = "复制";
            copy.SetBounds(400, 418, 80, 30);
            copy.Click += delegate { try { Clipboard.SetText(_text.Text); } catch { } };
            Controls.Add(copy);

            Button close = new Button();
            close.Text = "关闭";
            close.SetBounds(490, 418, 80, 30);
            close.DialogResult = DialogResult.Cancel;
            Controls.Add(close);

            CancelButton = close;
            BuildText();
        }

        private void BuildText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("名称        : " + _d.Name);
            sb.AppendLine("主机名/FQDN : " + _d.Hostname);
            sb.AppendLine("IP          : " + _d.LastIp);
            sb.AppendLine("MAC         : " + _d.Mac);
            sb.AppendLine("开放服务    : " + _d.Services);
            sb.AppendLine("系统        : " + MainForm.OsText(_d));
            sb.AppendLine("SSH banner  : " + _d.SshBanner);
            sb.AppendLine("SSH 状态    : " + MainForm.AuthText(_d.SshAuth) +
                          (string.IsNullOrEmpty(_d.SshErr) ? "" : "（" + _d.SshErr + "）"));
            sb.AppendLine("延迟        : " + (string.IsNullOrEmpty(_d.Rtt) ? "" : _d.Rtt + " ms"));
            sb.AppendLine("RDP 证书    : " + _d.RdpCert);
            if (!string.IsNullOrEmpty(_d.HostKey))
            {
                sb.AppendLine("公钥指纹    : " + _d.HostKey);
                sb.AppendLine("              （SHA256 公钥指纹，非私钥，不能用于登录）");
            }
            sb.AppendLine("Host 名称   : " + _d.Alias);
            sb.AppendLine("SSH 用户    : " + _d.User);
            sb.AppendLine("别名        : " + _d.Extra);
            sb.AppendLine("最近更新    : " + _d.LastSeen);
            _text.Text = sb.ToString();
        }

        private void DoRefresh()
        {
            Cursor = Cursors.WaitCursor;
            _status.Text = "正在探测...";
            Application.DoEvents();
            try
            {
                if (_refresh != null) _refresh(_d);
                BuildText();
                _status.Text = "已刷新：" + _d.LastSeen;
            }
            catch (Exception ex)
            {
                _status.Text = "刷新失败：" + ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }
    }

    internal class MainForm : Form
    {
        private const string TaskName = "RemoteHostsManager";
        private const int MarginSide = 20;

        private DeviceStore _store;
        private Settings _settings;
        private bool _loading;

        private DataGridView _grid;
        private Badge _badge;
        private Label _lblAuto, _lblInterval, _lblLastRun, _lblCount;
        private TextBox _txtLog;

        private RoundButton _btnUpdate, _btnRepair, _btnToggle, _btnSettings, _btnOpenHosts, _btnRefresh;
        private RoundButton _btnScan, _btnAdd, _btnDelete, _btnSsh;
        private RoundButton _btnOpenLog, _btnClearLog, _btnCopyLog;

        private CardPanel _deviceCard, _logCard;
        private Panel _splitBar;
        private int _logHeight = 176;
        private bool _splitDrag;
        private int _splitStartY;
        private int _splitStartLog;

        private string _lastState = "";

        public MainForm()
        {
            InitUi();
            Icon = AppPaths.LoadIcon(32);

            try { AppPaths.EnsureExtracted(); } catch { }

            _store = DeviceStore.Load();
            _store.SeedFromHostsIfEmpty();
            _settings = Settings.Load();
            AdoptExistingAliases();

            ReloadGrid();
            EnsureTask();
            RefreshStatus(true);

            // 窗口显示后补齐缺失的设备详情（迁移来的设备没有 MAC/服务等）
            Shown += delegate { CollectMissingDetails(); };
        }

        private void InitUi()
        {
            Text = "Remote Hosts Manager";
            ClientSize = new Size(1000, 700);
            MinimumSize = new Size(900, 600);
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Ui.PageBg;
            Font = Ui.FontKey;
            DoubleBuffered = true;

            HeaderPanel header = new HeaderPanel();
            header.SetBounds(0, 0, ClientSize.Width, 64);
            header.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            header.DoubleClick += delegate
            {
                WindowState = WindowState == FormWindowState.Maximized
                    ? FormWindowState.Normal : FormWindowState.Maximized;
            };
            Controls.Add(header);

            // ---------- 状态条 ----------
            CardPanel statusCard = new CardPanel();
            statusCard.SetBounds(MarginSide, 74, ClientSize.Width - MarginSide * 2, 60);
            statusCard.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            Controls.Add(statusCard);

            TableLayoutPanel st = new TableLayoutPanel();
            st.SetBounds(2, 2, statusCard.Width - 4, statusCard.Height - 4);
            st.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            st.Padding = new Padding(16, 4, 16, 4);
            st.ColumnCount = 8;
            st.RowCount = 1;
            st.BackColor = Ui.Surface;
            float[] widths = { 8F, 15F, 8F, 15F, 8F, 15F, 8F, 23F };
            for (int i = 0; i < widths.Length; i++)
            {
                st.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, widths[i]));
            }
            st.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            statusCard.Controls.Add(st);

            st.Controls.Add(GridKey("任务状态"), 0, 0);
            _badge = new Badge();
            _badge.SetBounds(0, 0, 100, 26);
            _badge.Anchor = AnchorStyles.Left;
            _badge.Margin = new Padding(0);
            st.Controls.Add(_badge, 1, 0);

            st.Controls.Add(GridKey("自动更新"), 2, 0);
            _lblAuto = GridValueSmall();
            st.Controls.Add(_lblAuto, 3, 0);

            st.Controls.Add(GridKey("更新间隔"), 4, 0);
            _lblInterval = GridValueSmall();
            st.Controls.Add(_lblInterval, 5, 0);

            st.Controls.Add(GridKey("最近运行"), 6, 0);
            _lblLastRun = GridValueSmall();
            st.Controls.Add(_lblLastRun, 7, 0);

            // ---------- 设备卡片 ----------
            CardPanel deviceCard = new CardPanel();
            deviceCard.SetBounds(MarginSide, 146, ClientSize.Width - MarginSide * 2, ClientSize.Height - 388);
            deviceCard.Anchor = AnchorStyles.None;
            Controls.Add(deviceCard);
            _deviceCard = deviceCard;

            Label devTitle = new Label();
            devTitle.Text = "远程设备";
            devTitle.SetBounds(18, 8, 200, 22);
            devTitle.ForeColor = Ui.TextMain;
            devTitle.BackColor = Ui.Surface;
            devTitle.Font = Ui.FontCardTitle;
            deviceCard.Controls.Add(devTitle);

            _lblCount = new Label();
            _lblCount.SetBounds(110, 10, 360, 20);
            _lblCount.ForeColor = Ui.TextMuted;
            _lblCount.BackColor = Ui.Surface;
            _lblCount.Font = Ui.FontHint;
            deviceCard.Controls.Add(_lblCount);

            // 卡片右上角操作
            _btnSsh = MakeSmallButton("SSH 连接", 0, 6, 100);
            _btnSsh.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnSsh.Left = deviceCard.Width - 18 - 100;
            _btnSsh.Click += delegate { DoSsh(); };
            deviceCard.Controls.Add(_btnSsh);

            _btnDelete = MakeSmallButton("删除", 0, 6, 80);
            _btnDelete.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnDelete.Left = deviceCard.Width - 18 - 100 - 8 - 80;
            _btnDelete.Click += delegate { DoDelete(); };
            deviceCard.Controls.Add(_btnDelete);

            _btnAdd = MakeSmallButton("添加", 0, 6, 80);
            _btnAdd.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnAdd.Left = deviceCard.Width - 18 - 100 - 8 - 80 - 8 - 80;
            _btnAdd.Click += delegate { DoAdd(); };
            deviceCard.Controls.Add(_btnAdd);

            _btnScan = MakeSmallButton("扫描设备", 0, 6, 100);
            _btnScan.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnScan.Left = deviceCard.Width - 18 - 100 - 8 - 80 - 8 - 80 - 8 - 100;
            _btnScan.Click += delegate { DoDiscover(); };
            deviceCard.Controls.Add(_btnScan);

            _grid = new DataGridView();
            _grid.SetBounds(14, 38, deviceCard.Width - 28, deviceCard.Height - 48);
            _grid.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _grid.BackgroundColor = Color.FromArgb(248, 250, 252);
            _grid.BorderStyle = BorderStyle.None;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            _grid.MultiSelect = true;
            _grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            _grid.ColumnHeadersHeight = 30;
            _grid.RowTemplate.Height = 28;
            _grid.GridColor = Ui.Border;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(241, 245, 249);
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = Ui.TextMuted;
            _grid.ColumnHeadersDefaultCellStyle.Font = Ui.FontHint;
            _grid.DefaultCellStyle.BackColor = Color.White;
            _grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(219, 234, 254);
            _grid.DefaultCellStyle.SelectionForeColor = Ui.TextMain;
            _grid.DefaultCellStyle.Font = Ui.FontKey;
            _grid.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);

            DataGridViewCheckBoxColumn c0 = new DataGridViewCheckBoxColumn();
            c0.HeaderText = "启用"; c0.FillWeight = 6; c0.MinimumWidth = 40;
            _grid.Columns.Add(c0);

            DataGridViewTextBoxColumn c1 = new DataGridViewTextBoxColumn();
            c1.HeaderText = "名称"; c1.FillWeight = 14;
            _grid.Columns.Add(c1);

            DataGridViewTextBoxColumn c2 = new DataGridViewTextBoxColumn();
            c2.HeaderText = "主机名 / FQDN"; c2.FillWeight = 24;
            _grid.Columns.Add(c2);

            DataGridViewTextBoxColumn c3 = new DataGridViewTextBoxColumn();
            c3.HeaderText = "IP"; c3.FillWeight = 10; c3.ReadOnly = true;
            _grid.Columns.Add(c3);

            DataGridViewTextBoxColumn c4 = new DataGridViewTextBoxColumn();
            c4.HeaderText = "Host 名称"; c4.FillWeight = 12;
            _grid.Columns.Add(c4);

            DataGridViewTextBoxColumn c5 = new DataGridViewTextBoxColumn();
            c5.HeaderText = "SSH 用户"; c5.FillWeight = 10;
            _grid.Columns.Add(c5);

            DataGridViewTextBoxColumn c6 = new DataGridViewTextBoxColumn();
            c6.HeaderText = "别名（hosts）"; c6.FillWeight = 10;
            _grid.Columns.Add(c6);

            DataGridViewTextBoxColumn c7 = new DataGridViewTextBoxColumn();
            c7.HeaderText = "结果"; c7.FillWeight = 14; c7.ReadOnly = true;
            _grid.Columns.Add(c7);

            DataGridViewTextBoxColumn c8 = new DataGridViewTextBoxColumn();
            c8.HeaderText = "SSH 状态";
            c8.FillWeight = 8;
            c8.ReadOnly = true;
            c8.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            _grid.Columns.Add(c8);

            DataGridViewTextBoxColumn c9 = new DataGridViewTextBoxColumn();
            c9.HeaderText = "设备详情";
            c9.FillWeight = 34;
            c9.ReadOnly = true;
            c9.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _grid.Columns.Add(c9);

            _grid.CellValueChanged += delegate(object s, DataGridViewCellEventArgs e) { OnGridEdited(e.RowIndex); };
            _grid.CurrentCellDirtyStateChanged += delegate
            {
                if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _grid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex >= 0) DoEditDevice();
            };
            deviceCard.Controls.Add(_grid);

            // 右键菜单：设备的所有可定制项都在「编辑设备」里
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("编辑设备…", null, delegate { DoEditDevice(); });
            menu.Items.Add("设备详情…", null, delegate { DoDetails(); });
            menu.Items.Add("SSH 连接", null, delegate { DoSsh(); });
            menu.Items.Add("启用 / 禁用", null, delegate { DoToggleDevice(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("复制 SSH 命令", null, delegate { DoCopySsh(); });
            menu.Items.Add("复制公钥（去授权）", null, delegate { DoCopyPublicKey(); });
            menu.Items.Add("打开 SSH 配置", null, delegate { OpenWithNotepad(AppPaths.SshConfigPath); });
            menu.Items.Add("清理同名手写 Host 块", null, delegate { DoCleanupManualBlocks(); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("删除设备", null, delegate { DoDelete(); });
            _grid.ContextMenuStrip = menu;

            _grid.CellMouseDown += delegate(object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.RowIndex < _grid.Rows.Count)
                {
                    _grid.ClearSelection();
                    _grid.Rows[e.RowIndex].Selected = true;
                    int col = e.ColumnIndex >= 0 ? e.ColumnIndex : 0;
                    _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[col];
                }
            };

            // ---------- 操作按钮 ----------
            _btnUpdate = MakeButton("立即更新", 20, 0, 124, 34, true, "");
            _btnUpdate.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            _btnUpdate.Click += delegate { DoUpdate(); };
            Controls.Add(_btnUpdate);

            _btnRepair = MakeButton("修复 / 重建任务", 0, 0, 170, 34, false, "");
            _btnRepair.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnRepair.Click += delegate { DoRepair(); };
            Controls.Add(_btnRepair);

            _btnToggle = MakeButton("暂停自动更新", 0, 0, 160, 34, false, "");
            _btnToggle.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnToggle.Click += delegate { DoToggle(); };
            Controls.Add(_btnToggle);

            _btnSettings = MakeButton("设置…", 0, 0, 100, 34, false, "");
            _btnSettings.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnSettings.Click += delegate { DoSettings(); };
            Controls.Add(_btnSettings);

            _btnOpenHosts = MakeButton("打开 hosts", 0, 0, 120, 34, false, "");
            _btnOpenHosts.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnOpenHosts.Click += delegate { OpenWithNotepad(AppPaths.HostsPath); };
            Controls.Add(_btnOpenHosts);

            _btnRefresh = MakeButton("刷新", 0, 0, 90, 34, false, "");
            _btnRefresh.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
            _btnRefresh.Click += delegate { RefreshAll(); };
            Controls.Add(_btnRefresh);

            foreach (RoundButton b in new RoundButton[] { _btnUpdate, _btnRepair, _btnToggle, _btnSettings, _btnOpenHosts, _btnRefresh })
            {
                b.Anchor = AnchorStyles.None;
            }

            // ---------- 日志卡片 ----------
            CardPanel logCard = new CardPanel();
            logCard.SetBounds(MarginSide, ClientSize.Height - 188, ClientSize.Width - MarginSide * 2, 176);
            logCard.Anchor = AnchorStyles.None;
            Controls.Add(logCard);
            _logCard = logCard;

            Label logTitle = new Label();
            logTitle.Text = "运行日志";
            logTitle.SetBounds(18, 8, 200, 22);
            logTitle.ForeColor = Ui.TextMain;
            logTitle.BackColor = Ui.Surface;
            logTitle.Font = Ui.FontCardTitle;
            logCard.Controls.Add(logTitle);

            _btnCopyLog = MakeSmallButton("复制", 0, 4, 80);
            _btnCopyLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnCopyLog.Left = logCard.Width - 18 - 80;
            _btnCopyLog.Click += delegate { CopyState(); };
            logCard.Controls.Add(_btnCopyLog);

            _btnClearLog = MakeSmallButton("清空", 0, 4, 80);
            _btnClearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnClearLog.Left = logCard.Width - 18 - 80 - 8 - 80;
            _btnClearLog.Click += delegate { ClearLog(); };
            logCard.Controls.Add(_btnClearLog);

            _btnOpenLog = MakeSmallButton("打开日志", 0, 4, 90);
            _btnOpenLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _btnOpenLog.Left = logCard.Width - 18 - 80 - 8 - 80 - 8 - 90;
            _btnOpenLog.Click += delegate { OpenLog(); };
            logCard.Controls.Add(_btnOpenLog);

            _txtLog = new TextBox();
            _txtLog.SetBounds(14, 34, logCard.Width - 28, logCard.Height - 44);
            _txtLog.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            _txtLog.Multiline = true;
            _txtLog.ReadOnly = true;
            _txtLog.ScrollBars = ScrollBars.Both;
            _txtLog.WordWrap = false;
            _txtLog.BorderStyle = BorderStyle.None;
            _txtLog.BackColor = Color.FromArgb(248, 250, 252);
            _txtLog.ForeColor = Ui.TextMain;
            _txtLog.Font = Ui.FontMono;
            logCard.Controls.Add(_txtLog);

            // 可拖拽分隔条：向上拖大日志区（最大 1/3 窗口高），设备表格自动缩小
            _splitBar = new Panel();
            _splitBar.BackColor = Ui.PageBg;
            _splitBar.Cursor = Cursors.HSplit;
            _splitBar.Anchor = AnchorStyles.None;
            _splitBar.Paint += delegate(object s, PaintEventArgs e)
            {
                // 贯穿整宽的细分割线，不要中间的小握把
                using (Pen pen = new Pen(Color.FromArgb(203, 213, 225)))
                {
                    int y = _splitBar.Height / 2;
                    e.Graphics.DrawLine(pen, 0, y, _splitBar.Width, y);
                }
            };
            _splitBar.MouseDown += delegate
            {
                _splitDrag = true;
                _splitStartY = Control.MousePosition.Y;
                _splitStartLog = _logHeight;
                _splitBar.Capture = true;
            };
            _splitBar.MouseMove += delegate
            {
                if (!_splitDrag) return;
                int delta = Control.MousePosition.Y - _splitStartY;
                SetLogHeight(_splitStartLog - delta);
            };
            _splitBar.MouseUp += delegate
            {
                _splitDrag = false;
                _splitBar.Capture = false;
            };
            Controls.Add(_splitBar);
            _splitBar.BringToFront();

            Resize += delegate { LayoutVertical(); };
            LayoutVertical();
        }

        private void LayoutVertical()
        {
            int w = ClientSize.Width;
            int h = ClientSize.Height;

            int min = 90;
            int maxByThird = Math.Max(min, h / 3);      // 日志最多占 1/3 高度
            int maxByDevice = Math.Max(min, h - 332);   // 设备区至少保留约 120px
            int max = Math.Min(maxByThird, maxByDevice);
            if (_logHeight > max) _logHeight = max;
            if (_logHeight < min) _logHeight = min;

            int logTop = h - 12 - _logHeight;
            int actionY = logTop - 44;

            _logCard.SetBounds(MarginSide, logTop, w - MarginSide * 2, _logHeight);
            _splitBar.SetBounds(MarginSide, logTop - 8, w - MarginSide * 2, 8);
            _deviceCard.SetBounds(MarginSide, 146, w - MarginSide * 2, Math.Max(120, actionY - 10 - 146));

            _btnUpdate.Left = 20;
            _btnUpdate.Top = actionY;

            int right = w - MarginSide;
            RoundButton[] rightButtons = { _btnRefresh, _btnOpenHosts, _btnSettings, _btnToggle, _btnRepair };
            foreach (RoundButton b in rightButtons)
            {
                b.Left = right - b.Width;
                b.Top = actionY;
                right = b.Left - 8;
            }
        }

        private void SetLogHeight(int h)
        {
            int min = 90;
            int maxByThird = Math.Max(min, ClientSize.Height / 3);
            int maxByDevice = Math.Max(min, ClientSize.Height - 332);
            int max = Math.Min(maxByThird, maxByDevice);
            _logHeight = Math.Min(max, Math.Max(min, h));
            LayoutVertical();
        }

        private static Label GridKey(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Dock = DockStyle.Fill;
            l.ForeColor = Ui.TextMuted;
            l.BackColor = Ui.Surface;
            l.Font = Ui.FontKey;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.Margin = new Padding(0);
            return l;
        }

        private static Label GridValueSmall()
        {
            Label l = new Label();
            l.Dock = DockStyle.Fill;
            l.ForeColor = Ui.TextMain;
            l.BackColor = Ui.Surface;
            l.Font = Ui.FontValue;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.AutoEllipsis = true;
            l.Margin = new Padding(0, 0, 12, 0);
            return l;
        }

        private static RoundButton MakeSmallButton(string text, int x, int y, int w)
        {
            RoundButton b = new RoundButton();
            b.Text = text;
            b.SetBounds(x, y, w, 26);
            b.Font = new Font("Microsoft YaHei UI", 8.5F);
            b.NormalColor = Color.White;
            b.HoverColor = Color.FromArgb(248, 250, 252);
            b.PressColor = Color.FromArgb(226, 232, 240);
            b.ForeColor = Ui.TextMain;
            b.BorderColor = Color.FromArgb(203, 213, 225);
            b.Radius = 7;
            return b;
        }

        private static RoundButton MakeButton(string text, int x, int y, int w, int h, bool primary, string glyph)
        {
            RoundButton b = new RoundButton();
            b.Text = text;
            b.Glyph = glyph;
            b.SetBounds(x, y, w, h);
            if (primary)
            {
                b.NormalColor = Ui.Accent;
                b.HoverColor = Ui.AccentHover;
                b.PressColor = Ui.AccentPress;
                b.ForeColor = Color.White;
                b.BorderColor = Color.Transparent;
            }
            return b;
        }

        private void Busy(bool on)
        {
            Cursor = on ? Cursors.WaitCursor : Cursors.Default;
            UseWaitCursor = on;
            Application.DoEvents();
        }

        private void ReloadGrid()
        {
            _loading = true;
            try
            {
                _grid.Rows.Clear();
                foreach (Device d in _store.Devices)
                {
                    int ri = _grid.Rows.Add(d.Enabled, d.Name, d.Hostname, d.LastIp, d.Alias, d.User, d.Extra, d.LastResult,
                        AuthDot(d.SshAuth), DetailText(d));

                    string tip = TooltipText(d);
                    foreach (DataGridViewCell cell in _grid.Rows[ri].Cells)
                    {
                        cell.ToolTipText = tip;
                    }

                    DataGridViewCell st = _grid.Rows[ri].Cells[8];
                    Color authColor = AuthColor(d.SshAuth);
                    st.Style.ForeColor = authColor;
                    st.Style.SelectionForeColor = authColor;   // 选中时也别被黑色覆盖
                    st.Style.Font = Ui.FontKeyBold;
                }
                UpdateCountLabel();

                // 设备少：显示「设备详情」列并让行高随内容自适应；设备多：隐藏该列、紧凑行高
                bool detailed = _store.Devices.Count <= 6;
                _grid.Columns[9].Visible = detailed;
                if (detailed)
                {
                    _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;
                }
                else
                {
                    _grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
                    _grid.RowTemplate.Height = 28;
                    foreach (DataGridViewRow row in _grid.Rows) row.Height = 28;
                }
            }
            finally { _loading = false; }
            HighlightConflicts();
        }

        private static string SystemShort(string banner)
        {
            if (string.IsNullOrWhiteSpace(banner)) return "";
            string s = banner.Trim();
            if (s.StartsWith("SSH-2.0-", StringComparison.OrdinalIgnoreCase)) s = s.Substring(8);
            else if (s.StartsWith("SSH-1.99-", StringComparison.OrdinalIgnoreCase)) s = s.Substring(9);
            return s;
        }

        internal static string AuthDot(string a)
        {
            switch (a)
            {
                case "ok":
                case "denied":
                case "nokey":
                case "nouser":
                case "refused":
                case "timeout":
                case "fail":
                    return "● " + AuthText(a);
                default:
                    return "● 未知";
            }
        }

        internal static string AuthText(string a)
        {
            switch (a)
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

        private static Color AuthColor(string a)
        {
            switch (a)
            {
                case "ok": return Ui.Success;
                case "denied":
                case "nokey":
                case "refused":
                case "fail": return Ui.Danger;
                case "nouser":
                case "timeout": return Ui.Warning;
                default: return Ui.TextMuted;
            }
        }

        internal static string OsText(Device d)
        {
            // 统一成 OS=...,KERNEL=... 的形式
            List<string> parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(d.Os)) parts.Add("OS=" + d.Os);
            if (!string.IsNullOrWhiteSpace(d.Kernel)) parts.Add("KERNEL=" + d.Kernel);
            if (parts.Count > 0) return string.Join(",", parts.ToArray());
            return SystemShort(d.SshBanner);
        }

        private static string DetailText(Device d)
        {
            // 一行一个「标签: 值」，按重要程度从上往下
            List<string> lines = new List<string>();
            if (!string.IsNullOrWhiteSpace(d.LastIp)) lines.Add("IP: " + d.LastIp);
            if (!string.IsNullOrWhiteSpace(d.Mac)) lines.Add("MAC: " + d.Mac);
            if (!string.IsNullOrWhiteSpace(d.Services)) lines.Add("服务: " + d.Services);
            string os = OsText(d);
            if (!string.IsNullOrWhiteSpace(os)) lines.Add("系统: " + os);
            if (!string.IsNullOrWhiteSpace(d.Rtt)) lines.Add("延迟: " + d.Rtt + " ms");
            if (!string.IsNullOrWhiteSpace(d.RdpCert)) lines.Add("RDP 证书: " + d.RdpCert);
            if (!string.IsNullOrWhiteSpace(d.SshAuth) && d.SshAuth != "ok")
            {
                lines.Add("SSH 状态: " + AuthText(d.SshAuth) +
                          (string.IsNullOrWhiteSpace(d.SshErr) ? "" : "（" + d.SshErr + "）"));
            }
            if (!string.IsNullOrWhiteSpace(d.LastSeen)) lines.Add("更新: " + d.LastSeen);
            if (lines.Count == 0) lines.Add("（暂无详情，右键「设备详情…」刷新）");
            return string.Join("\r\n", lines.ToArray());
        }

        private static string TooltipText(Device d)
        {
            // 浮窗不展示 host key 指纹，避免被误认为密钥
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("名称: " + d.Name);
            sb.AppendLine("主机名: " + d.Hostname);
            if (!string.IsNullOrWhiteSpace(d.LastIp)) sb.AppendLine("IP: " + d.LastIp);
            if (!string.IsNullOrWhiteSpace(d.Mac)) sb.AppendLine("MAC: " + d.Mac);
            if (!string.IsNullOrWhiteSpace(d.Services)) sb.AppendLine("服务: " + d.Services);
            string os = OsText(d);
            if (!string.IsNullOrWhiteSpace(os)) sb.AppendLine("系统: " + os);
            if (!string.IsNullOrWhiteSpace(d.Rtt)) sb.AppendLine("延迟: " + d.Rtt + " ms");
            if (!string.IsNullOrWhiteSpace(d.RdpCert)) sb.AppendLine("RDP 证书: " + d.RdpCert);
            sb.AppendLine("SSH 状态: " + AuthText(d.SshAuth) +
                          (string.IsNullOrWhiteSpace(d.SshErr) ? "" : "（" + d.SshErr + "）"));
            if (!string.IsNullOrWhiteSpace(d.Alias)) sb.AppendLine("Host 名称: " + d.Alias);
            if (!string.IsNullOrWhiteSpace(d.User)) sb.AppendLine("SSH 用户: " + d.User);
            if (!string.IsNullOrWhiteSpace(d.Extra)) sb.AppendLine("别名: " + d.Extra);
            if (!string.IsNullOrWhiteSpace(d.LastSeen)) sb.AppendLine("最近更新: " + d.LastSeen);
            return sb.ToString().TrimEnd();
        }

        private void CollectMissingDetails()
        {
            bool any = false;
            Busy(true);
            try
            {
                foreach (Device d in _store.Devices)
                {
                    // 服务信息缺失，或开了 SSH 但还没检测过密钥状态，都补采一次
                    bool need = string.IsNullOrWhiteSpace(d.Services)
                             || (d.Services.IndexOf("SSH", StringComparison.OrdinalIgnoreCase) >= 0
                                 && string.IsNullOrWhiteSpace(d.SshAuth));
                    if (need)
                    {
                        CollectDetails(d);
                        any = true;
                    }
                }
                if (any)
                {
                    ReloadGrid();
                    RefreshStatus(false);
                }
            }
            catch { }
            finally { Busy(false); }
        }

        private void HighlightConflicts()
        {
            Dictionary<string, int> hostCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> aliasCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (Device d in _store.Devices)
            {
                CountName(hostCounts, d.Hostname);
                foreach (string x in SplitNames(d.Extra)) CountName(hostCounts, x);
                CountName(aliasCounts, d.Alias);
            }

            for (int i = 0; i < _store.Devices.Count && i < _grid.Rows.Count; i++)
            {
                Device d = _store.Devices[i];

                bool hostBad = !string.IsNullOrWhiteSpace(d.Hostname) && CountOf(hostCounts, d.Hostname) > 1;
                bool aliasBad = !string.IsNullOrWhiteSpace(d.Alias) && CountOf(aliasCounts, d.Alias) > 1;

                string normExtra;
                string fmtErr = DeviceStore.ValidateExtra(d.Extra, out normExtra);

                bool extraBad = fmtErr.Length > 0;
                if (!extraBad)
                {
                    foreach (string x in SplitNames(d.Extra))
                    {
                        if (CountOf(hostCounts, x) > 1 ||
                            string.Equals(x, d.Hostname, StringComparison.OrdinalIgnoreCase))
                        {
                            extraBad = true;
                            break;
                        }
                    }
                }

                StyleCell(i, 2, hostBad ? "与其他 Host 设备重复" : "");
                StyleCell(i, 4, aliasBad ? "与其他 Host 设备重复" : "");
                StyleCell(i, 6, fmtErr.Length > 0 ? "别名分隔符混用" : (extraBad ? "与其他 Host 设备重复" : ""));
            }
        }

        private static void CountName(Dictionary<string, int> map, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            string k = name.Trim().ToLowerInvariant();
            int n;
            map.TryGetValue(k, out n);
            map[k] = n + 1;
        }

        private static int CountOf(Dictionary<string, int> map, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return 0;
            int n;
            return map.TryGetValue(name.Trim().ToLowerInvariant(), out n) ? n : 0;
        }

        private void StyleCell(int row, int col, string message)
        {
            DataGridViewCell c = _grid.Rows[row].Cells[col];
            if (!string.IsNullOrEmpty(message))
            {
                c.Style.BackColor = Color.FromArgb(254, 226, 226);
                c.Style.ForeColor = Ui.Danger;
                c.ToolTipText = message;
            }
            else
            {
                c.Style.BackColor = Color.Empty;
                c.Style.ForeColor = Color.Empty;
                c.ToolTipText = "";
            }
        }

        private void UpdateCountLabel()
        {
            int enabled = 0;
            foreach (Device d in _store.Devices) if (d.Enabled) enabled++;
            _lblCount.Text = "共 " + _store.Devices.Count + " 台，已启用 " + enabled + " 台";
        }

        private void OnGridEdited(int row)
        {
            if (_loading || row < 0 || row >= _store.Devices.Count) return;

            Device d = _store.Devices[row];
            string hostname = CellText(row, 2);
            string alias = CellText(row, 4);

            string normExtra;
            string fmtErr = DeviceStore.ValidateExtra(CellText(row, 6), out normExtra);
            if (fmtErr.Length > 0)
            {
                MessageBox.Show(fmtErr, "别名格式", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ReloadGrid();
                return;
            }
            string extra = normExtra;

            List<string> conflicts = FindNameConflicts(d, hostname, alias, extra);
            if (conflicts.Count > 0)
            {
                MessageBox.Show("名称冲突，已还原：\r\n\r\n- " + string.Join("\r\n- ", conflicts.ToArray()),
                    "名称冲突", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                ReloadGrid();
                return;
            }

            d.Enabled  = Convert.ToBoolean(_grid.Rows[row].Cells[0].Value ?? false);
            d.Name     = CellText(row, 1);
            d.Hostname = hostname;
            d.Alias    = alias;
            d.User     = CellText(row, 5);
            d.Extra    = extra;
            _store.Save();
            UpdateCountLabel();
            HighlightConflicts();
        }

        private string CellText(int row, int col)
        {
            object v = _grid.Rows[row].Cells[col].Value;
            return v == null ? "" : v.ToString().Trim();
        }

        private static string[] SplitNames(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new string[0];
            List<string> list = new List<string>();
            foreach (string p in text.Split(new char[] { ' ', '\t', ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = p.Trim();
                if (s.Length == 0) continue;
                bool dup = false;
                foreach (string x in list)
                {
                    if (string.Equals(x, s, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                }
                if (!dup) list.Add(s);
            }
            return list.ToArray();
        }

        private static string NormalizeNames(string text)
        {
            return DeviceStore.NormalizeExtra(text);
        }

        private static bool NameInExtras(Device d, string name)
        {
            foreach (string x in SplitNames(d.Extra))
            {
                if (string.Equals(x, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // 跨设备校验：主机名、Host 名称、附加名称都不能重复
        private List<string> FindNameConflicts(Device target, string hostname, string alias, string extra)
        {
            List<string> errors = new List<string>();
            string[] extras = SplitNames(extra);

            if (!string.IsNullOrWhiteSpace(hostname))
            {
                foreach (string e in extras)
                {
                    if (string.Equals(e, hostname, StringComparison.OrdinalIgnoreCase))
                        errors.Add("别名 " + e + " 与自己的主机名重复");
                }
            }

            foreach (Device d in _store.Devices)
            {
                if (ReferenceEquals(d, target)) continue;

                if (!string.IsNullOrWhiteSpace(hostname) &&
                    string.Equals(d.Hostname, hostname, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add("主机名 " + hostname + " 与其他 Host 设备「" + d.Name + "」重复");
                }

                if (!string.IsNullOrWhiteSpace(alias) &&
                    string.Equals(d.Alias, alias, StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add("Host 名称 " + alias + " 与其他 Host 设备「" + d.Name + "」重复");
                }

                foreach (string e in extras)
                {
                    if (string.Equals(d.Hostname, e, StringComparison.OrdinalIgnoreCase) || NameInExtras(d, e))
                        errors.Add("别名 " + e + " 与其他 Host 设备「" + d.Name + "」重复");
                }

                if (!string.IsNullOrWhiteSpace(hostname) && NameInExtras(d, hostname))
                {
                    errors.Add("主机名 " + hostname + " 与其他 Host 设备「" + d.Name + "」的附加名称重复");
                }
            }

            List<string> uniq = new List<string>();
            foreach (string e in errors)
            {
                if (!uniq.Contains(e)) uniq.Add(e);
            }
            return uniq;
        }

        private void EnsureTask()
        {
            try
            {
                int code;
                string outp = AppPaths.RunScript("status.ps1", "", out code);
                bool exists = outp.IndexOf("EXISTS=1", StringComparison.OrdinalIgnoreCase) >= 0;
                string execLine = GetLine(outp, "EXEC=");

                if (!exists || !string.Equals(execLine, AppPaths.ExePath, StringComparison.OrdinalIgnoreCase))
                {
                    RegisterTask();
                }

            }
            catch { }
        }

        private static string GetLine(string text, string prefix)
        {
            foreach (string line in text.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return line.Substring(prefix.Length).Trim();
            }
            return "";
        }

        private bool RegisterTask()
        {
            string args = " -ExePath \"" + AppPaths.ExePath + "\""
                        + " -IntervalHours " + _settings.IntervalHours
                        + " -Boot " + (_settings.Boot ? 1 : 0)
                        + " -Logon " + (_settings.Logon ? 1 : 0)
                        + " -Network " + (_settings.Network ? 1 : 0);
            int code;
            AppPaths.RunScript("register-task.ps1", args, out code);
            return code == 0;
        }

        private void RefreshAll()
        {
            _store = DeviceStore.Load();
            ReloadGrid();
            RefreshStatus(true);
        }

        private void RefreshStatus(bool loadLog)
        {
            Busy(true);
            try
            {
                int code;
                string outp = AppPaths.RunScript("status.ps1", "", out code);
                Dictionary<string, string> st = ParseKv(outp);

                bool exists = Get(st, "EXISTS") == "1";
                _lastState = Get(st, "STATE");

                if (!exists)
                {
                    _badge.Text = "不存在";
                    _badge.Fill = Ui.Danger;
                    _lblAuto.Text = "未启用";
                    _lblAuto.ForeColor = Ui.Danger;
                    _lblInterval.Text = "—";
                    _lblLastRun.Text = "—";
                    _btnToggle.Text = "恢复自动更新";
                    _btnToggle.Glyph = "";
                }
                else
                {
                    bool disabled = string.Equals(_lastState, "Disabled", StringComparison.OrdinalIgnoreCase);
                    _badge.Text = disabled ? "已暂停" : _lastState;
                    _badge.Fill = disabled ? Ui.Warning : Ui.Success;

                    _lblAuto.Text = disabled ? "已暂停" : "开启";
                    _lblAuto.ForeColor = disabled ? Ui.Warning : Ui.Success;

                    int iv = ParseInterval(Get(st, "INTERVAL"));
                    _lblInterval.Text = iv > 0 ? ("每 " + iv + " 小时") : "关闭定时";

                    string last = Get(st, "LAST_RUN");
                    string res = Get(st, "LAST_RESULT");
                    _lblLastRun.Text = string.IsNullOrEmpty(last) || last.StartsWith("0001")
                        ? "从未运行"
                        : last + "（" + res + "）";

                    _btnToggle.Text = disabled ? "恢复自动更新" : "暂停自动更新";
                    _btnToggle.Glyph = disabled ? "" : "";
                }

                _badge.Invalidate();
                if (loadLog) _txtLog.Text = Tail(AppPaths.LogPath, 200);
            }
            finally
            {
                Busy(false);
                LayoutVertical();
            }
        }

        private void DoUpdate()
        {
            _store.Save();
            Busy(true);
            try
            {
                int code;
                AppPaths.RunScript("update-hosts.ps1", AppPaths.UpdateArgs, out code);
                RefreshAll();
                string tail = Tail(AppPaths.LogPath, 4);
                MessageBox.Show(
                    (code == 0 ? "更新完成。\r\n\r\n" : "更新失败（退出码 " + code + "）。\r\n\r\n") + tail,
                    "立即更新", MessageBoxButtons.OK,
                    code == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("更新失败：\r\n" + ex.Message, "立即更新",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Busy(false); }
        }

        private void DoDiscover()
        {
            Busy(true);
            try
            {
                int code;
                string outp = AppPaths.RunScript("discover.ps1", "", out code);
                int added = 0;

                foreach (string line in outp.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] p = line.Split('\t');
                    if (p.Length < 3) continue;
                    string name = p[0].Trim();
                    string fqdn = p.Length > 1 ? p[1].Trim() : "";
                    string ip   = p.Length > 2 ? p[2].Trim() : "";
                    string ports = p.Length > 3 ? p[3].Trim() : "";
                    string mac   = p.Length > 4 ? p[4].Trim() : "";
                    if (string.IsNullOrEmpty(ip)) continue;
                    if (ExistsDevice(name, fqdn, ip)) continue;

                    Device d = new Device();
                    d.Enabled = false;
                    d.Name = name;
                    d.Hostname = fqdn;
                    d.LastIp = ip;
                    d.Alias = DeviceStore.DeriveAlias(name);
                    d.User = Environment.UserName;
                    d.Mac = mac;
                    d.Services = ServicesFromPorts(ports);
                    d.LastSeen = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    d.LastResult = "已发现" + (ports.Length > 0 ? " [" + ports.Replace(",", "/") + "]" : "");
                    _store.Devices.Add(d);
                    added++;
                }

                if (added > 0) { _store.Save(); ReloadGrid(); }
                MessageBox.Show("扫描完成，新发现 " + added + " 台可远程设备（默认未勾选，勾选后点「立即更新」）。",
                    "扫描设备", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("扫描失败：\r\n" + ex.Message, "扫描设备", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Busy(false); }
        }

        private bool ExistsDevice(string name, string fqdn, string ip)
        {
            foreach (Device d in _store.Devices)
            {
                if (!string.IsNullOrEmpty(fqdn) && string.Equals(d.Hostname, fqdn, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrEmpty(ip) && string.Equals(d.LastIp, ip, StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrEmpty(name) && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void DoAdd()
        {
            Device d = new Device();
            d.Enabled = true;
            d.Name = "新设备";
            d.Alias = "host";
            d.User = Environment.UserName;
            d.LastResult = "待更新";
            _store.Devices.Add(d);
            _store.Save();
            ReloadGrid();

            int last = _grid.Rows.Count - 1;
            if (last >= 0)
            {
                _grid.ClearSelection();
                _grid.Rows[last].Selected = true;
                _grid.CurrentCell = _grid.Rows[last].Cells[1];
                _grid.BeginEdit(true);
            }
        }

        private void DoDelete()
        {
            List<int> indices = new List<int>();
            foreach (DataGridViewRow row in _grid.SelectedRows)
            {
                if (row.Index >= 0 && row.Index < _store.Devices.Count) indices.Add(row.Index);
            }
            if (indices.Count == 0 && _grid.CurrentRow != null && _grid.CurrentRow.Index >= 0)
            {
                indices.Add(_grid.CurrentRow.Index);
            }
            if (indices.Count == 0) return;

            indices.Sort();
            for (int i = indices.Count - 1; i >= 0; i--) _store.Devices.RemoveAt(indices[i]);
            _store.Save();
            ReloadGrid();
        }

        private Device CurrentDevice()
        {
            if (_grid.CurrentRow == null) return null;
            int i = _grid.CurrentRow.Index;
            if (i < 0 || i >= _store.Devices.Count) return null;
            return _store.Devices[i];
        }

        // 启动时：如果 ~/.ssh/config 里有手写 Host 块的 HostName 与设备一致，
        // 就采纳它作为设备的 Host 名称（例如接管手写的别名）。
        private void AdoptExistingAliases()
        {
            try
            {
                string cfg = AppPaths.SshConfigPath;
                if (!File.Exists(cfg)) return;

                List<string> hosts = new List<string>();
                List<string> hostNames = new List<string>();
                bool inManaged = false;
                string curHost = null;
                string curHostName = null;

                foreach (string raw in File.ReadAllLines(cfg))
                {
                    string t = raw.Trim();

                    if (t.StartsWith("# >>> RemoteHostsManager:", StringComparison.OrdinalIgnoreCase)) { inManaged = true; continue; }
                    if (t.StartsWith("# <<< RemoteHostsManager:", StringComparison.OrdinalIgnoreCase)) { inManaged = false; continue; }
                    if (inManaged) continue;

                    if (t.StartsWith("Host ", StringComparison.OrdinalIgnoreCase))
                    {
                        if (curHost != null) { hosts.Add(curHost); hostNames.Add(curHostName ?? ""); }
                        curHost = t.Substring(5).Trim();
                        curHostName = null;
                        if (curHost.Length == 0 || curHost.IndexOf('*') >= 0 || curHost.IndexOf('?') >= 0 || curHost.IndexOf(' ') >= 0)
                        {
                            curHost = null;   // 通配/多值块跳过
                        }
                    }
                    else if (curHost != null && t.StartsWith("HostName ", StringComparison.OrdinalIgnoreCase))
                    {
                        curHostName = t.Substring(9).Trim();
                    }
                }
                if (curHost != null) { hosts.Add(curHost); hostNames.Add(curHostName ?? ""); }

                bool changed = false;
                foreach (Device d in _store.Devices)
                {
                    if (string.IsNullOrWhiteSpace(d.Hostname)) continue;
                    string derived = DeviceStore.DeriveAlias(d.Name);
                    bool isDerived = string.IsNullOrWhiteSpace(d.Alias)
                                  || string.Equals(d.Alias, derived, StringComparison.OrdinalIgnoreCase);
                    if (!isDerived) continue;

                    for (int i = 0; i < hosts.Count; i++)
                    {
                        if (string.IsNullOrWhiteSpace(hostNames[i])) continue;
                        if (!string.Equals(hostNames[i], d.Hostname, StringComparison.OrdinalIgnoreCase)) continue;

                        string old = d.Alias;
                        d.Alias = hosts[i];
                        changed = true;

                        int code;
                        if (!string.IsNullOrEmpty(old) && !string.Equals(old, d.Alias, StringComparison.OrdinalIgnoreCase))
                        {
                            AppPaths.RunScript("ssh-alias.ps1", " -Alias \"" + old + "\" -Remove", out code);
                        }
                        AppPaths.RunScript("ssh-alias.ps1",
                            " -Alias \"" + d.Alias + "\" -HostName \"" + d.Hostname + "\" -User \"" + (d.User ?? "") + "\"",
                            out code);

                        // 接管后清掉同名手写块（只删只有 HostName/User 的简单块，先备份）
                        TryRemoveManualBlock(d.Alias);
                        break;
                    }
                }

                if (changed) _store.Save();

                // 已有受管块时，顺手清掉同名的简单手写重复块
                foreach (Device d in _store.Devices)
                {
                    if (string.IsNullOrWhiteSpace(d.Alias)) continue;
                    if (HasManagedBlock(d.Alias)) TryRemoveManualBlock(d.Alias);
                }
            }
            catch { }
        }

        private static bool HasManagedBlock(string alias)
        {
            try
            {
                string cfg = AppPaths.SshConfigPath;
                if (!File.Exists(cfg)) return false;
                string marker = "# >>> RemoteHostsManager: " + alias;
                foreach (string line in File.ReadAllLines(cfg))
                {
                    if (string.Equals(line.Trim(), marker, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        private static bool IsSimpleManualHostBlock(string[] lines, int startIndex, int endIndex)
        {
            for (int i = startIndex + 1; i < endIndex; i++)
            {
                string t = lines[i].Trim();
                if (t.Length == 0 || t.StartsWith("#")) continue;
                if (t.StartsWith("HostName ", StringComparison.OrdinalIgnoreCase)) continue;
                if (t.StartsWith("User ", StringComparison.OrdinalIgnoreCase)) continue;
                return false;   // 有 Port/IdentityFile/ProxyJump 等额外配置，保守起见不删
            }
            return true;
        }

        private bool TryRemoveManualBlock(string alias)
        {
            try
            {
                string cfg = AppPaths.SshConfigPath;
                if (!File.Exists(cfg)) return false;

                string[] lines = File.ReadAllLines(cfg);
                List<int> remove = new List<int>();
                bool inManaged = false;

                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();

                    if (t.StartsWith("# >>> RemoteHostsManager:", StringComparison.OrdinalIgnoreCase)) { inManaged = true; continue; }
                    if (t.StartsWith("# <<< RemoteHostsManager:", StringComparison.OrdinalIgnoreCase)) { inManaged = false; continue; }
                    if (inManaged) continue;

                    if (!t.StartsWith("Host ", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.Equals(t.Substring(5).Trim(), alias, StringComparison.OrdinalIgnoreCase)) continue;

                    int end = i + 1;
                    while (end < lines.Length)
                    {
                        string nt = lines[end].Trim();
                        if (nt.StartsWith("Host ", StringComparison.OrdinalIgnoreCase)) break;
                        if (nt.StartsWith("# >>> RemoteHostsManager:", StringComparison.OrdinalIgnoreCase)) break;
                        end++;
                    }

                    if (IsSimpleManualHostBlock(lines, i, end))
                    {
                        for (int k = i; k < end; k++) remove.Add(k);
                    }
                    i = end - 1;
                }

                if (remove.Count == 0) return false;

                File.Copy(cfg, cfg + ".rh.bak", true);
                List<string> outLines = new List<string>();
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!remove.Contains(i)) outLines.Add(lines[i]);
                }
                File.WriteAllLines(cfg, outLines.ToArray(), new UTF8Encoding(false));
                return true;
            }
            catch { return false; }
        }

        private void DoCleanupManualBlocks()
        {
            Device d = CurrentDevice();
            if (d == null)
            {
                MessageBox.Show("先在列表里选中一台设备。", "清理同名手写块", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string alias = string.IsNullOrWhiteSpace(d.Alias) ? DeviceStore.DeriveAlias(d.Name) : d.Alias;
            if (string.IsNullOrWhiteSpace(alias)) return;

            string cfg = AppPaths.SshConfigPath;
            if (!File.Exists(cfg)) return;

            try
            {
                string[] lines = File.ReadAllLines(cfg);
                List<string> outLines = new List<string>();
                bool inManaged = false;
                bool inDrop = false;
                int removed = 0;

                foreach (string raw in lines)
                {
                    string t = raw.Trim();

                    if (t.StartsWith("# >>> RemoteHostsManager:", StringComparison.OrdinalIgnoreCase))
                    {
                        inManaged = true; inDrop = false; outLines.Add(raw); continue;
                    }
                    if (t.StartsWith("# <<< RemoteHostsManager:", StringComparison.OrdinalIgnoreCase))
                    {
                        inManaged = false; inDrop = false; outLines.Add(raw); continue;
                    }
                    if (inManaged) { outLines.Add(raw); continue; }

                    if (t.StartsWith("Host ", StringComparison.OrdinalIgnoreCase))
                    {
                        string name = t.Substring(5).Trim();
                        inDrop = string.Equals(name, alias, StringComparison.OrdinalIgnoreCase);
                        if (inDrop) { removed++; continue; }
                    }
                    else if (inDrop)
                    {
                        continue;
                    }

                    outLines.Add(raw);
                }

                if (removed == 0)
                {
                    MessageBox.Show("没有找到与「" + alias + "」同名的手写 Host 块。", "清理同名手写块",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                File.Copy(cfg, cfg + ".rh.bak", true);
                File.WriteAllLines(cfg, outLines.ToArray(), new UTF8Encoding(false));
                MessageBox.Show("已删除 " + removed + " 个手写 Host 块（备份：" + cfg + ".rh.bak）。",
                    "清理同名手写块", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("清理失败：\r\n" + ex.Message, "清理同名手写块",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DoEditDevice()
        {
            Device d = CurrentDevice();
            if (d == null)
            {
                MessageBox.Show("先在列表里选中一台设备。", "编辑设备", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (DeviceEditDialog dlg = new DeviceEditDialog(d, delegate(string h, string a, string e)
            {
                List<string> msgs = new List<string>();
                string norm;
                string fmt = DeviceStore.ValidateExtra(e, out norm);
                if (fmt.Length > 0)
                {
                    msgs.Add(fmt);
                    return msgs;
                }
                msgs.AddRange(FindNameConflicts(d, h, a, norm));
                return msgs;
            }))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string normExtra;
                string fmtErr = DeviceStore.ValidateExtra(dlg.Extra, out normExtra);
                if (fmtErr.Length > 0)
                {
                    MessageBox.Show(fmtErr, "别名格式", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string newExtra = normExtra;
                List<string> conflicts = FindNameConflicts(d, dlg.HostName, dlg.Alias, newExtra);
                if (conflicts.Count > 0)
                {
                    MessageBox.Show("名称冲突，未保存：\r\n\r\n- " + string.Join("\r\n- ", conflicts.ToArray()),
                        "编辑设备", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string oldAlias = d.Alias;
                d.Name = dlg.DeviceName;
                d.Hostname = dlg.HostName;
                d.Alias = dlg.Alias;
                d.User = dlg.UserName;
                d.Extra = newExtra;
                d.Enabled = dlg.IsEnabled;
                _store.Save();
                ReloadGrid();

                // 保存即同步 ~/.ssh/config：别名改了先删旧受管块，再写新块
                Busy(true);
                try
                {
                    int code;
                    if (!string.IsNullOrEmpty(oldAlias) &&
                        !string.Equals(oldAlias, d.Alias, StringComparison.OrdinalIgnoreCase))
                    {
                        AppPaths.RunScript("ssh-alias.ps1", " -Alias \"" + oldAlias + "\" -Remove", out code);
                    }
                    if (!string.IsNullOrEmpty(d.Alias))
                    {
                        string target = string.IsNullOrWhiteSpace(d.Hostname)
                            ? (string.IsNullOrWhiteSpace(d.Name) ? "" : d.Name + ".local")
                            : d.Hostname;
                        if (!string.IsNullOrEmpty(target))
                        {
                            AppPaths.RunScript("ssh-alias.ps1",
                                " -Alias \"" + d.Alias + "\" -HostName \"" + target + "\" -User \"" + (d.User ?? "") + "\"",
                                out code);
                        }
                    }
                }
                finally { Busy(false); }

                // 保存后立即应用 hosts：附加名称/主机名改完不用再点「立即更新」
                Busy(true);
                try
                {
                    int updCode;
                    AppPaths.RunScript("update-hosts.ps1", AppPaths.UpdateArgs, out updCode);
                    RefreshAll();
                    if (updCode != 0)
                    {
                        MessageBox.Show("已保存，但更新 hosts 失败（退出码 " + updCode + "）。",
                            "编辑设备", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                finally { Busy(false); }
            }
        }

        private Dictionary<string, string> CollectDetails(Device d)
        {
            string target = !string.IsNullOrWhiteSpace(d.LastIp)
                ? d.LastIp
                : (!string.IsNullOrWhiteSpace(d.Hostname) ? d.Hostname : d.Name);
            if (string.IsNullOrWhiteSpace(target)) return new Dictionary<string, string>();

            int code;
            string outp = AppPaths.RunScript("details.ps1",
                " -Target \"" + target + "\" -User \"" + (d.User ?? "") + "\"", out code);
            Dictionary<string, string> kv = ParseKv(outp);

            if (Get(kv, "IP").Length > 0) d.LastIp = Get(kv, "IP");
            d.Mac = Get(kv, "MAC");
            d.Services = Get(kv, "SERVICES");
            d.Rtt = Get(kv, "RTT");
            d.SshBanner = Get(kv, "SSH_BANNER");
            d.HostKey = Get(kv, "HOSTKEY");
            d.RdpCert = Get(kv, "RDP_CERT");
            d.LastSeen = Get(kv, "LAST_SEEN");
            d.SshAuth = Get(kv, "SSH_AUTH");
            d.SshErr = Get(kv, "SSH_ERR");
            d.Os = Get(kv, "OS");
            d.Kernel = Get(kv, "KERNEL");
            _store.Save();
            return kv;
        }

        private void DoDetails()
        {
            Device d = CurrentDevice();
            if (d == null)
            {
                MessageBox.Show("先在列表里选中一台设备。", "设备详情", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (DeviceDetailsDialog dlg = new DeviceDetailsDialog(d, CollectDetails))
            {
                dlg.ShowDialog(this);
            }
            ReloadGrid();
            HighlightConflicts();
        }

        private static string ServicesFromPorts(string ports)
        {
            List<string> list = new List<string>();
            if (!string.IsNullOrWhiteSpace(ports))
            {
                foreach (string p in ports.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    switch (p.Trim())
                    {
                        case "22": list.Add("SSH"); break;
                        case "139": list.Add("NetBIOS"); break;
                        case "445": list.Add("SMB"); break;
                        case "3389": list.Add("RDP"); break;
                        case "5900": list.Add("VNC"); break;
                        case "5985": list.Add("WinRM"); break;
                        case "5986": list.Add("WinRM-TLS"); break;
                    }
                }
            }
            return string.Join(",", list.ToArray());
        }

        private void DoToggleDevice()
        {
            Device d = CurrentDevice();
            if (d == null) return;
            d.Enabled = !d.Enabled;
            _store.Save();
            ReloadGrid();
        }

        private void DoCopySsh()
        {
            Device d = CurrentDevice();
            if (d == null) return;
            string a = string.IsNullOrWhiteSpace(d.Alias) ? DeviceStore.DeriveAlias(d.Name) : d.Alias;
            if (string.IsNullOrWhiteSpace(a)) return;
            try
            {
                Clipboard.SetText("ssh " + a);
                MessageBox.Show("已复制：ssh " + a, "复制 SSH 命令", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch { }
        }

        private void DoCopyPublicKey()
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
                string[] candidates = { "id_ed25519.pub", "id_rsa.pub", "id_ecdsa.pub" };
                foreach (string f in candidates)
                {
                    string p = Path.Combine(dir, f);
                    if (!File.Exists(p)) continue;

                    string key = File.ReadAllText(p).Trim();
                    Clipboard.SetText(key);
                    MessageBox.Show(
                        "已复制公钥：\r\n\r\n" + key + "\r\n\r\n" +
                        "在目标设备上执行：\r\n" +
                        "  mkdir -p ~/.ssh && chmod 700 ~/.ssh\r\n" +
                        "  echo '" + key + "' >> ~/.ssh/authorized_keys\r\n" +
                        "  chmod 600 ~/.ssh/authorized_keys\r\n\r\n" +
                        "注意：没有可用密钥时无法远程更新，只能通过密码登录一次或在本机控制台操作。",
                        "复制公钥", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                MessageBox.Show("本机没有找到公钥（~/.ssh/id_ed25519.pub 或 id_rsa.pub）。",
                    "复制公钥", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制失败：\r\n" + ex.Message, "复制公钥",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DoSsh()
        {
            Device d = CurrentDevice();
            if (d == null)
            {
                MessageBox.Show("先在列表里选中一台设备。", "SSH 连接", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string target = string.IsNullOrWhiteSpace(d.Hostname)
                ? (string.IsNullOrWhiteSpace(d.Name) ? "" : d.Name + ".local")
                : d.Hostname;
            if (string.IsNullOrWhiteSpace(target))
            {
                MessageBox.Show("这台设备还没有主机名。", "SSH 连接", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(d.Alias)) d.Alias = DeviceStore.DeriveAlias(d.Name);
            if (string.IsNullOrWhiteSpace(d.Alias))
            {
                MessageBox.Show("请先填写 SSH 别名。", "SSH 连接", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _store.Save();
            Busy(true);
            try
            {
                int code;
                AppPaths.RunScript("ssh-alias.ps1",
                    " -Alias \"" + d.Alias + "\" -HostName \"" + target + "\" -User \"" + (d.User ?? "") + "\"",
                    out code);
                ReloadGrid();
                Process.Start("cmd.exe", "/k ssh " + d.Alias);
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动 SSH 失败：\r\n" + ex.Message, "SSH 连接",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Busy(false); }
        }

        private void DoSettings()
        {
            using (SettingsDialog dlg = new SettingsDialog(_settings))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                if (!dlg.HasAnyTrigger())
                {
                    MessageBox.Show("至少保留一个触发条件。", "设置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                _settings.IntervalHours = dlg.IntervalHours;
                _settings.Boot = dlg.Boot;
                _settings.Logon = dlg.Logon;
                _settings.Network = dlg.Network;
                _settings.Save();

                Busy(true);
                try
                {
                    bool ok = RegisterTask();
                    RefreshStatus(true);
                    MessageBox.Show(ok ? "设置已应用，计划任务已重建。" : "应用失败，请查看日志。",
                        "设置", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                }
                finally { Busy(false); }
            }
        }

        private void DoRepair()
        {
            Busy(true);
            try
            {
                bool ok = RegisterTask();
                RefreshStatus(true);
                MessageBox.Show(ok ? "计划任务已重建。" : "重建失败，请查看日志。",
                    "修复 / 重建任务", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            finally { Busy(false); }
        }

        private void DoToggle()
        {
            if (!string.Equals(_lastState, "Ready", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(_lastState, "Disabled", StringComparison.OrdinalIgnoreCase))
            {
                DoRepair();
                return;
            }

            Busy(true);
            try
            {
                bool disabled = string.Equals(_lastState, "Disabled", StringComparison.OrdinalIgnoreCase);
                string cmd = (disabled ? "Enable-ScheduledTask" : "Disable-ScheduledTask")
                           + " -TaskName '" + TaskName + "' | Out-Null";
                AppPaths.RunCommand(cmd);
                RefreshStatus(true);
            }
            catch (Exception ex)
            {
                MessageBox.Show("切换失败：\r\n" + ex.Message, "自动更新",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { Busy(false); }
        }

        private void OpenWithNotepad(string path)
        {
            try
            {
                if (!File.Exists(path)) File.WriteAllText(path, "");
                Process.Start("notepad.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开失败：\r\n" + ex.Message, "Remote Hosts Manager",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenLog()
        {
            try { Directory.CreateDirectory(AppPaths.LogDir); } catch { }
            OpenWithNotepad(AppPaths.LogPath);
        }

        private void ClearLog()
        {
            try
            {
                Directory.CreateDirectory(AppPaths.LogDir);
                File.WriteAllText(AppPaths.LogPath, "");
                _txtLog.Text = "";
            }
            catch (Exception ex)
            {
                MessageBox.Show("清空失败：\r\n" + ex.Message, "Remote Hosts Manager",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CopyState()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("任务状态：" + _badge.Text);
                sb.AppendLine("自动更新：" + _lblAuto.Text);
                sb.AppendLine("更新间隔：" + _lblInterval.Text);
                sb.AppendLine("最近运行：" + _lblLastRun.Text);
                sb.AppendLine(_lblCount.Text);
                sb.AppendLine();
                foreach (Device d in _store.Devices)
                {
                    sb.AppendLine((d.Enabled ? "[x] " : "[ ] ") + d.Name + "  " + d.Hostname + "  " + d.LastIp
                                  + "  alias=" + d.Alias + "  user=" + d.User + "  " + d.LastResult);
                }
                if (_txtLog.Text.Length > 0) sb.AppendLine().AppendLine(_txtLog.Text);
                Clipboard.SetText(sb.ToString());
                MessageBox.Show("已复制到剪贴板。", "Remote Hosts Manager",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制失败：\r\n" + ex.Message, "Remote Hosts Manager",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string Tail(string path, int lines)
        {
            try
            {
                if (!File.Exists(path)) return "";
                string[] all = File.ReadAllLines(path);
                int start = Math.Max(0, all.Length - lines);
                return string.Join("\r\n", all, start, all.Length - start);
            }
            catch { return ""; }
        }

        private static int ParseInterval(string v)
        {
            if (string.IsNullOrEmpty(v)) return 0;
            v = v.Trim().ToUpperInvariant();
            if (!v.StartsWith("PT")) return 0;
            v = v.Substring(2);
            if (v.EndsWith("H"))
            {
                int h;
                if (int.TryParse(v.Substring(0, v.Length - 1), out h)) return h;
            }
            return 0;
        }

        private static Dictionary<string, string> ParseKv(string text)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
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
