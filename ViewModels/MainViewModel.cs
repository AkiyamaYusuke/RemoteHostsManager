using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace RemoteHosts
{
    internal sealed class MainViewModel : ObservableObject
    {
        private readonly IEngine _engine;
        private readonly IDialogService _dialogs;
        private readonly IInstaller _installer = new WindowsInstaller();
        private DeviceStore _store;
        private Settings _settings;

        private string _badgeText = "未知";
        private string _badgeState = "muted";
        private string _autoText = "";
        private string _autoState = "muted";
        private string _intervalText = "";
        private string _lastRunText = "";
        private string _countText = "";
        private string _logText = "";
        private string _message = "";
        private bool _taskExists;
        private bool _isTaskDisabled = true;
        private string _lastState = "";
        private string _inventoryCountText = "";
        private bool _hasInventory;
        private bool _inventoryScanning;
        private bool _inventoryOverlayVisible;
        private bool _discoverBusy;
        private bool _inventoryBusy;
        private DeviceViewModel _selectedDevice;
        private SshAccountViewModel _selectedAccount;

        public MainViewModel(IEngine engine, IDialogService dialogs)
        {
            _engine = engine;
            _dialogs = dialogs;

            Devices = new ObservableCollection<DeviceViewModel>();
            Inventory = new ObservableCollection<DeviceViewModel>();
            Columns = new TableColumns();

            RefreshCommand = new RelayCommand(delegate { Refresh(); });
            DiscoverCommand = new RelayCommand(delegate { Discover(); });
            InventoryCommand = new RelayCommand(delegate { ScanInventory(); });
            ClearInventoryCommand = new RelayCommand(delegate { ClearInventory(); });
            AddCommand = new RelayCommand(delegate { AddDevice(); });
            DeleteCommand = new RelayCommand(delegate { DeleteSelectedDevice(); }, delegate { return HasSelection(); });
            EditCommand = new RelayCommand(delegate { EditSelected(); }, delegate { return HasSelection(); });
            DetailsCommand = new RelayCommand(delegate { ShowDetails(); }, delegate { return HasSelection(); });
            SshCommand = new RelayCommand(delegate { ConnectSsh(); }, delegate { return HasSelection(); });
            ToggleDeviceCommand = new RelayCommand(delegate { ToggleDevice(); }, delegate { return HasSelection(); });
            CopySshCommand = new RelayCommand(delegate { CopySsh(); }, delegate { return HasSelection(); });
            CopyPublicKeyCommand = new RelayCommand(delegate { CopyPublicKey(); });
            OpenSshConfigCommand = new RelayCommand(delegate { OpenWithNotepad(AppPaths.SshConfigPath); });
            CleanupBlocksCommand = new RelayCommand(delegate { CleanupBlocks(); }, delegate { return HasSelection(); });
            SettingsCommand = new RelayCommand(delegate { OpenSettings(); });
            OpenLogCommand = new RelayCommand(delegate { OpenLog(); });
            ClearLogCommand = new RelayCommand(delegate { ClearLog(); });
            CopyCommand = new RelayCommand(delegate { CopyState(); });

            // 主题切换后刷新依赖转换器的状态颜色
            ThemeManager.ThemeChanged += delegate
            {
                try
                {
                    RefreshStatus();
                    foreach (DeviceViewModel d in Devices) d.RaiseAll();
                }
                catch { }
            };
        }

        public ObservableCollection<DeviceViewModel> Devices { get; private set; }

        // 只读设备清单：不写入 devices.tsv，不参与 hosts/SSH/删除等操作
        public ObservableCollection<DeviceViewModel> Inventory { get; private set; }
        public TableColumns Columns { get; private set; }

        // 设备/用户列表重载后触发，界面据此重新计算列宽
        public event Action LayoutChanged;

        public ICommand RefreshCommand { get; private set; }
        public ICommand DiscoverCommand { get; private set; }
        public ICommand InventoryCommand { get; private set; }
        public ICommand ClearInventoryCommand { get; private set; }
        public ICommand AddCommand { get; private set; }
        public ICommand DeleteCommand { get; private set; }
        public ICommand EditCommand { get; private set; }
        public ICommand DetailsCommand { get; private set; }
        public ICommand SshCommand { get; private set; }
        public ICommand ToggleDeviceCommand { get; private set; }
        public ICommand CopySshCommand { get; private set; }
        public ICommand CopyPublicKeyCommand { get; private set; }
        public ICommand OpenSshConfigCommand { get; private set; }
        public ICommand CleanupBlocksCommand { get; private set; }
        public ICommand SettingsCommand { get; private set; }
        public ICommand OpenLogCommand { get; private set; }
        public ICommand ClearLogCommand { get; private set; }
        public ICommand CopyCommand { get; private set; }

        public string Subtitle
        {
            get
            {
                string v = "";
                try
                {
                    AssemblyInformationalVersionAttribute a =
                        (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                            Assembly.GetExecutingAssembly(), typeof(AssemblyInformationalVersionAttribute));
                    if (a != null && !string.IsNullOrEmpty(a.InformationalVersion)) v = " · " + a.InformationalVersion;
                }
                catch { }
                return "局域网远程设备 · hosts 自动更新 · SSH 快捷连接" + v;
            }
        }

        public string BadgeText { get { return _badgeText; } private set { Set(ref _badgeText, value); } }
        public string BadgeState { get { return _badgeState; } private set { Set(ref _badgeState, value); } }
        public string AutoText { get { return _autoText; } private set { Set(ref _autoText, value); } }
        public string AutoState { get { return _autoState; } private set { Set(ref _autoState, value); } }
        public string IntervalText { get { return _intervalText; } private set { Set(ref _intervalText, value); } }
        public string LastRunText { get { return _lastRunText; } private set { Set(ref _lastRunText, value); } }
        public string CountText { get { return _countText; } private set { Set(ref _countText, value); } }
        public string LogText { get { return _logText; } private set { Set(ref _logText, value); } }
        public string Message { get { return _message; } private set { Set(ref _message, value); } }
        public bool HasInventory { get { return _hasInventory; } private set { Set(ref _hasInventory, value); } }

        public bool InventoryScanning
        {
            get { return _inventoryScanning; }
            private set
            {
                if (!Set(ref _inventoryScanning, value)) return;
                Raise("CanClearInventory");
                UpdateInventoryCount();
            }
        }

        public bool CanClearInventory { get { return !_inventoryScanning; } }

        public bool InventoryOverlayVisible
        {
            get { return _inventoryOverlayVisible; }
            private set { Set(ref _inventoryOverlayVisible, value); }
        }

        public string InventoryCountText { get { return _inventoryCountText; } private set { Set(ref _inventoryCountText, value); } }
        public bool TaskExists { get { return _taskExists; } private set { Set(ref _taskExists, value); } }
        public bool IsTaskDisabled { get { return _isTaskDisabled; } private set { Set(ref _isTaskDisabled, value); } }

        public DeviceViewModel SelectedDevice
        {
            get { return _selectedDevice; }
            set
            {
                if (ReferenceEquals(_selectedDevice, value)) return;
                if (_selectedDevice != null) _selectedDevice.IsSelected = false;
                if (Set(ref _selectedDevice, value))
                {
                    if (value != null) value.IsSelected = true;
                    RaiseSelectionCommands();
                }
            }
        }

        public SshAccountViewModel SelectedAccount
        {
            get { return _selectedAccount; }
            set
            {
                if (ReferenceEquals(_selectedAccount, value)) return;
                if (_selectedAccount != null) _selectedAccount.IsSelected = false;
                _selectedAccount = value;
                Raise("SelectedAccount");
                if (value != null)
                {
                    value.IsSelected = true;
                    SelectedDevice = value.Device;
                }
                RaiseSelectionCommands();
            }
        }

        public void SelectAccount(SshAccountViewModel account)
        {
            SelectedAccount = account;
        }

        public void SelectDevice(DeviceViewModel device)
        {
            if (device == null) return;
            SelectedDevice = device;
            SelectedAccount = device.Users.FirstOrDefault();
        }

        private void RaiseSelectionCommands()
        {
            ((RelayCommand)DeleteCommand).RaiseCanExecuteChanged();
            ((RelayCommand)EditCommand).RaiseCanExecuteChanged();
            ((RelayCommand)DetailsCommand).RaiseCanExecuteChanged();
            ((RelayCommand)SshCommand).RaiseCanExecuteChanged();
            ((RelayCommand)ToggleDeviceCommand).RaiseCanExecuteChanged();
            ((RelayCommand)CopySshCommand).RaiseCanExecuteChanged();
            ((RelayCommand)CleanupBlocksCommand).RaiseCanExecuteChanged();
        }

        private bool HasSelection()
        {
            return SelectedDevice != null;
        }

        // ------------------------------------------------------------
        // 初始化 / 刷新
        // ------------------------------------------------------------
        public void Initialize()
        {
            _store = DeviceStore.Load();
            _store.SeedFromHostsIfEmpty();
            _settings = Settings.Load();
            LoadDevices();
            RefreshStatus();
            if (!App.SuppressTaskEnsure) EnsureTask();
        }

        private void LoadDevices()
        {
            string keepName = SelectedDevice == null ? null : SelectedDevice.Name;
            string keepUser = SelectedAccount == null ? null : SelectedAccount.User;

            Devices.Clear();
            foreach (Device d in _store.Devices.OrderBy(x => x.Name))
                Devices.Add(new DeviceViewModel(d, OnDeviceChanged));

            UpdateCount();

            // 首次打开不自动选中任何行，避免常驻高亮；只有用户点过行或操作后才保留选中
            SelectedAccount = null;
            SelectedDevice = string.IsNullOrWhiteSpace(keepName)
                ? null
                : Devices.FirstOrDefault(x => x.Name == keepName);
            if (SelectedDevice != null)
            {
                SelectedAccount = SelectedDevice.Users.FirstOrDefault(
                                      a => DeviceStore.SameUser(a.User, keepUser))
                                  ?? SelectedDevice.Users.FirstOrDefault();
            }

            RefreshInventory();
            if (LayoutChanged != null) LayoutChanged();
        }

        private void OnDeviceChanged(DeviceViewModel vm)
        {
            _store.Save();
            UpdateCount();
        }

        private void UpdateCount()
        {
            int devices = Devices.Count;
            int users = Devices.Sum(x => x.Users.Count);
            int enabled = Devices.Count(x => x.Enabled);
            CountText = "共 " + devices + " 台设备（" + users + " 个 SSH 用户），已启用 " + enabled + " 台";
        }

        private void Refresh()
        {
            _store = DeviceStore.Load();
            LoadDevices();
            RefreshStatus();
            Message = "已刷新";
        }

        private void RefreshStatus()
        {
            Dictionary<string, string> kv = ParseKv(_engine.TaskStatus());
            TaskExists = Get(kv, "EXISTS") == "1";
            _lastState = Get(kv, "STATE");
            IsTaskDisabled = !TaskExists || string.Equals(_lastState, "Disabled", StringComparison.OrdinalIgnoreCase);

            if (!TaskExists)
            {
                BadgeText = "不存在";
                BadgeState = "danger";
                AutoText = "未启用";
                AutoState = "danger";
                IntervalText = "—";
                LastRunText = "—";
            }
            else
            {
                BadgeText = IsTaskDisabled ? "已暂停" : StateText(_lastState);
                BadgeState = IsTaskDisabled ? "warning" : "success";
                AutoText = IsTaskDisabled ? "已暂停" : "开启";
                AutoState = IsTaskDisabled ? "warning" : "success";

                int iv = ParseInterval(Get(kv, "INTERVAL"));
                IntervalText = iv > 0 ? "每 " + iv + " 小时" : "关闭定时";
                LastRunText = Get(kv, "LAST_RUN");
                if (string.IsNullOrEmpty(LastRunText) || LastRunText.StartsWith("0001")) LastRunText = "从未运行";
                else LastRunText += "（" + Get(kv, "LAST_RESULT") + "）";
            }

            RefreshLog();
        }

        // 计划任务应指向的 exe：已安装时用安装副本，否则用当前运行的 exe
        private string TaskExePath
        {
            get
            {
                // light（便携构建）始终使用自身路径，不接管已安装副本
                if (App.ForcePortable || !_installer.IsInstalled) return AppPaths.ExePath;
                return _installer.InstalledExe;
            }
        }

        // 启动时保持计划任务指向正确的 exe
        private void EnsureTask()
        {
            try
            {
                Dictionary<string, string> kv = ParseKv(_engine.TaskStatus());
                bool exists = Get(kv, "EXISTS") == "1";
                string exec = Get(kv, "EXEC");

                // 任务已存在且指向正确：不打扰用户
                if (exists && string.Equals(exec, TaskExePath, StringComparison.OrdinalIgnoreCase)) return;

                // 缺失或指向旧路径：自动请求一次管理员权限注册/修复
                int code = RegisterTaskCore();
                RefreshStatus();

                if (code == 0) Message = "已自动注册/修复计划任务";
                else if (code == -1) Message = "自动更新任务未注册：已取消管理员授权，可在设置中修复";
                else Message = "自动更新任务注册失败，可在设置中修复";
            }
            catch { }
        }

        // ------------------------------------------------------------
        // 扫描 / 增删
        // ------------------------------------------------------------
        private async void Discover()
        {
            if (_discoverBusy) return;
            _discoverBusy = true;
            IScanProgress progress = null;
            try
            {
                progress = _dialogs.ShowScanProgress("扫描设备", "正在探测局域网主机…");

                // 网络扫描放到后台，界面保持动画响应；发现一台就更新一次状态
                int liveCount = 0;
                var stream = new Progress<string>(delegate(string line)
                {
                    if (string.IsNullOrEmpty(line)) return;
                    liveCount++;
                    progress.SetStatus("已发现 " + liveCount + " 台，继续扫描…");
                });
                string outp = await Task.Run(() => _engine.DiscoverLines(stream));
                progress.SetStatus("正在整理结果并检查 SSH 用户…");

                int added = 0;
                int refreshed = 0;
                int addedUsers = 0;

                await Task.Run(delegate
                {
                    string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    var matched = new HashSet<Device>();

                    foreach (string line in outp.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string[] p = line.Split('\t');
                        if (p.Length < 3) continue;
                        string name = p[0].Trim();
                        string fqdn = p.Length > 1 ? p[1].Trim() : "";
                        string ip = p.Length > 2 ? p[2].Trim() : "";
                        string ports = p.Length > 3 ? p[3].Trim() : "";
                        string mac = p.Length > 4 ? p[4].Trim() : "";
                        if (string.IsNullOrEmpty(ip)) continue;

                        // 已在列表：刷新设备级动态信息，不重复添加
                        Device existing = FindDevice(name, fqdn, ip);
                        if (existing != null)
                        {
                            if (!string.IsNullOrWhiteSpace(ip) &&
                                !string.Equals(existing.LastIp, ip, StringComparison.OrdinalIgnoreCase))
                                existing.LastIp = ip;
                            if (!string.IsNullOrWhiteSpace(mac) &&
                                !string.Equals(existing.Mac, mac, StringComparison.OrdinalIgnoreCase))
                                existing.Mac = mac;
                            if (!string.IsNullOrWhiteSpace(ports))
                                existing.Services = ServicesFromPorts(ports);
                            if (string.IsNullOrWhiteSpace(existing.Name) && !string.IsNullOrWhiteSpace(name))
                                existing.Name = name;
                            if (string.IsNullOrWhiteSpace(existing.Hostname) && !string.IsNullOrWhiteSpace(fqdn))
                                existing.Hostname = fqdn;
                            existing.LastSeen = now;

                            if (matched.Add(existing)) refreshed++;
                            continue;
                        }

                        Device d = new Device();
                        d.Enabled = false;
                        d.Name = name;
                        d.Hostname = fqdn;
                        d.LastIp = ip;
                        d.Mac = mac;
                        d.Services = ServicesFromPorts(ports);
                        d.LastResult = "已发现" + (ports.Length > 0 ? " [" + ports.Replace(",", "/") + "]" : "");
                        d.LastSeen = now;
                        d.Accounts.Add(new SshAccount
                        {
                            User = Environment.UserName,
                            Alias = UniqueAlias(DeviceStore.DeriveAlias(name))
                        });
                        _store.Devices.Add(d);
                        added++;
                    }

                    addedUsers = DiscoverSshUsers();
                    int probedUsers = ProbeUnknownSshUsers();

                    if (added > 0 || refreshed > 0 || addedUsers > 0 || probedUsers > 0)
                        _store.Save();
                });

                LoadDevices();

                string summary = "新增 " + added + " 台，列表中已有 " + refreshed +
                                 " 台未重复添加（已刷新 IP / MAC / 服务 / 时间），新增 " +
                                 addedUsers + " 个 SSH 用户（默认未勾选，勾选后点「立即更新」）。";
                Message = "扫描完成：新增 " + added + " 台 / 刷新 " + refreshed +
                          " 台 / 用户 +" + addedUsers;
                progress.Complete("扫描完成", summary, true);
            }
            catch (Exception ex)
            {
                if (progress != null) progress.Complete("扫描失败", ex.Message, false);
                else _dialogs.ShowError("扫描失败：\r\n" + ex.Message);
            }
            finally { _discoverBusy = false; }
        }

        // 只读设备清单：立即展开面板；扫描到一台就加一行，第一台出现后撤掉覆盖动画
        private async void ScanInventory()
        {
            if (_inventoryBusy) return;
            _inventoryBusy = true;
            try
            {
                Inventory.Clear();
                HasInventory = true;
                InventoryOverlayVisible = true;
                InventoryScanning = true;
                Message = "正在扫描局域网设备…";

                string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                void AddLine(string line)
                {
                    string[] p = line.Split('\t');
                    if (p.Length < 3) return;
                    string name = p[0].Trim();
                    string fqdn = p.Length > 1 ? p[1].Trim() : "";
                    string ip = p.Length > 2 ? p[2].Trim() : "";
                    string ports = p.Length > 3 ? p[3].Trim() : "";
                    string mac = p.Length > 4 ? p[4].Trim() : "";
                    string banner = p.Length > 5 ? p[5].Trim() : "";
                    if (string.IsNullOrEmpty(ip)) return;
                    if (!seen.Add(ip)) return;

                    // 清单列出所有 ARP 设备；已管理的只作展示，不再参与管理
                    Device managed = FindDevice(name, fqdn, ip);

                    Device d = new Device();
                    d.InventoryOnly = true;
                    d.Enabled = managed != null && managed.Enabled;
                    d.Name = name;
                    d.Hostname = fqdn;
                    d.LastIp = ip;
                    d.Mac = mac;
                    d.Services = ServicesFromPorts(ports);
                    d.SshBanner = banner;
                    d.LastResult = managed != null ? "已管理"
                        : (string.IsNullOrWhiteSpace(ports) ? "仅清单" : "有管理端口");
                    d.LastSeen = now;

                    Inventory.Add(new DeviceViewModel(d, delegate { }));
                    InventoryOverlayVisible = false; // 第一台出现后只保留列表，不再盖转圈
                    UpdateInventoryCount();
                }

                var stream = new Progress<string>(AddLine);
                string outp = await Task.Run(() => _engine.InventoryLines(stream));

                // 兜底：补齐可能未被 Progress 投递的行（重复 IP 会自动跳过）
                foreach (string line in outp.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                    AddLine(line);

                InventoryOverlayVisible = false;
                InventoryScanning = false;
                Message = "设备清单：共 " + Inventory.Count + " 台（只读）";
            }
            catch (Exception ex)
            {
                InventoryOverlayVisible = false;
                InventoryScanning = false;
                _dialogs.ShowError("设备清单扫描失败：\r\n" + ex.Message);
            }
            finally { _inventoryBusy = false; }
        }

        private void ClearInventory()
        {
            if (_inventoryScanning) return;
            Inventory.Clear();
            HasInventory = false;
            UpdateInventoryCount();
            Message = "已清空设备清单";
        }

        private void UpdateInventoryCount()
        {
            if (InventoryScanning)
            {
                InventoryCountText = Inventory.Count == 0
                    ? "正在扫描…"
                    : "已发现 " + Inventory.Count + " 台，扫描中…";
            }
            else
            {
                InventoryCountText = "共 " + Inventory.Count + " 台（只读；已管理设备仅展示）";
            }
        }

        // 常规扫描/加载后，刷新清单条目的「已管理」状态；不删除条目，保持完整清单
        private void RefreshInventory()
        {
            foreach (DeviceViewModel inv in Inventory)
            {
                Device managed = FindDevice(inv.Name, inv.Hostname, inv.LastIp);
                inv.Model.Enabled = managed != null && managed.Enabled;
                inv.Model.LastResult = managed != null ? "已管理"
                    : (string.IsNullOrWhiteSpace(inv.Model.Services) ? "仅清单" : "有管理端口");
                inv.RaiseAll();
            }
            UpdateInventoryCount();
        }

        // 通过已有可用密钥执行只读命令枚举用户，按设备补 SSH 用户行
        private int DiscoverSshUsers()
        {
            int added = 0;
            var targets = _store.Devices.Where(HasSsh).ToList();

            foreach (Device device in targets)
            {
                string fqdn = device.Fqdn;
                if (string.IsNullOrWhiteSpace(fqdn)) continue;
                string target = string.IsNullOrWhiteSpace(device.LastIp) ? fqdn : device.LastIp;

                var candidates = new List<string>();
                foreach (SshAccount a in device.Accounts.OrderByDescending(x =>
                             string.Equals(x.SshAuth, "ok", StringComparison.OrdinalIgnoreCase)))
                {
                    AddCandidate(candidates, a.User);
                }
                AddCandidate(candidates, Environment.UserName);
                foreach (string u in SshConfigUsers(fqdn)) AddCandidate(candidates, u);
                if (candidates.Count == 0) continue;
                if (candidates.Count > 3) candidates = candidates.Take(3).ToList();

                List<string> found = null;
                string usedUser = null;
                foreach (string candidate in candidates)
                {
                    List<string> list = _engine.ListSshUsers(target, candidate);
                    if (list != null && list.Count > 0)
                    {
                        found = list;
                        usedUser = candidate;
                        break;
                    }
                }
                if (found == null || found.Count == 0) continue;

                int addedForDevice = 0;
                foreach (string user in found)
                {
                    if (string.IsNullOrWhiteSpace(user)) continue;
                    if (device.Accounts.Any(a => DeviceStore.SameUser(a.User, user))) continue;

                    device.Accounts.Add(new SshAccount
                    {
                        User = user,
                        Alias = UniqueAlias(DeviceStore.DeriveAlias(device.Name + "-" + user))
                    });
                    addedForDevice++;
                }
                if (addedForDevice > 0) device.LastResult = "已发现用户";
                added += addedForDevice;
            }
            return added;
        }

        // 已知账号名不等于该账号授权了本机密钥：逐个探测一次，填充 SSH 状态
        private int ProbeUnknownSshUsers()
        {
            int changed = 0;
            foreach (Device device in _store.Devices.Where(HasSsh).ToList())
            {
                string target = !string.IsNullOrWhiteSpace(device.LastIp) ? device.LastIp : device.Fqdn;
                if (string.IsNullOrWhiteSpace(target)) continue;

                foreach (SshAccount account in device.Accounts)
                {
                    if (!string.IsNullOrWhiteSpace(account.SshAuth)) continue;
                    if (string.IsNullOrWhiteSpace(account.User)) continue;

                    string err, os, kernel;
                    string auth = _engine.ProbeAuth(target, account.User, out err, out os, out kernel);
                    account.SshAuth = auth ?? "";
                    account.SshErr = err ?? "";
                    if (!string.IsNullOrWhiteSpace(os)) device.Os = os;
                    if (!string.IsNullOrWhiteSpace(kernel)) device.Kernel = kernel;
                    changed++;
                }
            }
            return changed;
        }

        private static bool HasSsh(Device d)
        {
            return (d.Services ?? "").IndexOf("SSH", StringComparison.OrdinalIgnoreCase) >= 0
                || d.Accounts.Any(a => string.Equals(a.SshAuth, "ok", StringComparison.OrdinalIgnoreCase));
        }

        private static void AddCandidate(List<string> list, string user)
        {
            user = (user ?? "").Trim();
            if (user.Length == 0) return;
            if (list.Any(x => string.Equals(x, user, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(user);
        }

        private string UniqueAlias(string baseAlias)
        {
            string b = DeviceStore.DeriveAlias(baseAlias);
            if (string.IsNullOrWhiteSpace(b)) b = "host";
            string alias = b;
            int n = 2;
            while (_store.Devices.SelectMany(d => d.Accounts)
                       .Any(a => string.Equals(a.Alias, alias, StringComparison.OrdinalIgnoreCase)))
                alias = b + "-" + (n++);
            return alias;
        }

        // 从 ~/.ssh/config 里找该主机已配置的 User，作为枚举候选
        private static List<string> SshConfigUsers(string fqdn)
        {
            var result = new List<string>();
            try
            {
                string cfg = AppPaths.SshConfigPath;
                if (!File.Exists(cfg)) return result;

                string host = null, hostName = null, user = null;
                Action add = delegate
                {
                    if (string.IsNullOrWhiteSpace(user)) return;
                    bool match = (!string.IsNullOrWhiteSpace(hostName)
                                    && string.Equals(hostName, fqdn, StringComparison.OrdinalIgnoreCase))
                              || (string.IsNullOrWhiteSpace(hostName)
                                    && !string.IsNullOrWhiteSpace(host)
                                    && string.Equals(host, fqdn, StringComparison.OrdinalIgnoreCase));
                    if (match) result.Add(user);
                };

                foreach (string raw in File.ReadAllLines(cfg))
                {
                    string t = raw.Trim();
                    if (t.Length == 0 || t.StartsWith("#")) continue;

                    if (t.StartsWith("Host ", StringComparison.OrdinalIgnoreCase))
                    {
                        add();
                        host = t.Substring(5).Trim();
                        hostName = null;
                        user = null;
                    }
                    else if (t.StartsWith("HostName ", StringComparison.OrdinalIgnoreCase))
                    {
                        hostName = t.Substring(9).Trim();
                    }
                    else if (t.StartsWith("User ", StringComparison.OrdinalIgnoreCase))
                    {
                        user = t.Substring(5).Trim();
                    }
                }
                add();
            }
            catch { }
            return result;
        }

        private void AddDevice()
        {
            Device d = new Device();
            d.Enabled = true;
            d.Name = "新设备";
            d.LastResult = "待更新";
            d.Accounts.Add(new SshAccount
            {
                User = Environment.UserName,
                Alias = UniqueAlias("host")
            });
            _store.Devices.Add(d);
            _store.Save();
            LoadDevices();
            SelectedDevice = Devices.LastOrDefault();
            EditSelected();
        }

        private void DeleteSelectedDevice()
        {
            if (SelectedDevice == null) return;
            DeviceViewModel vm = SelectedDevice;
            int users = vm.Users.Count;
            string msg = "删除设备「" + vm.Name + "」" +
                         (users > 1 ? "及其 " + users + " 个 SSH 用户" : "") +
                         "？hosts 里的条目不会自动删除。";
            if (!_dialogs.Confirm(msg)) return;

            _store.Devices.Remove(vm.Model);
            _store.Save();
            LoadDevices();
            Message = "已删除设备「" + vm.Name + "」";
        }

        public void DeleteAccount(SshAccountViewModel account)
        {
            if (account == null) return;
            Device device = account.Device.Model;
            string msg = "从设备「" + device.Name + "」删除 SSH 用户「" + account.User + "」？";
            if (!_dialogs.Confirm(msg)) return;

            SshAccount model = account.Model;
            device.Accounts.Remove(model);
            bool removeDevice = device.Accounts.Count == 0;
            if (removeDevice) _store.Devices.Remove(device);
            _store.Save();
            LoadDevices();
            Message = removeDevice
                ? "已删除最后一个用户，设备「" + device.Name + "」也已移除"
                : "已删除 SSH 用户「" + account.User + "」";
        }

        // ------------------------------------------------------------
        // 编辑 / 详情
        // ------------------------------------------------------------
        private void EditSelected()
        {
            if (SelectedAccount != null) EditAccount(SelectedAccount);
            else if (SelectedDevice != null) EditDevice(SelectedDevice);
        }

        public void EditDevice(DeviceViewModel vm)
        {
            if (vm == null) return;
            Device target = vm.Model;
            DeviceEditViewModel edit = new DeviceEditViewModel(target,
                delegate(DeviceEditViewModel m) { return ValidateDevice(target, m); });
            if (!_dialogs.ShowEdit(edit)) return;

            edit.ApplyTo(target);
            _store.Save();
            LoadDevices();

            int updateCode = UpdateHostsQuietly();
            Message = updateCode == 0 ? "已保存并应用到 hosts"
                    : updateCode == -1 ? "已保存；更新 hosts 已取消（需要管理员权限）"
                    : "已保存；hosts 更新失败";
        }

        public void EditAccount(SshAccountViewModel account)
        {
            if (account == null) return;
            Device device = account.Device.Model;
            SshAccount target = account.Model;
            AccountEditViewModel edit = new AccountEditViewModel(device, target,
                delegate(AccountEditViewModel m) { return ValidateAccount(device, target, m); });
            if (!_dialogs.ShowAccountEdit(edit)) return;

            edit.ApplyTo(target);
            _store.Save();
            LoadDevices();
            Message = "已保存 SSH 用户「" + target.User + "」";
        }

        public void AddAccount(DeviceViewModel deviceVm)
        {
            if (deviceVm == null) return;
            Device device = deviceVm.Model;
            SshAccount model = new SshAccount();
            AccountEditViewModel edit = new AccountEditViewModel(device, model,
                delegate(AccountEditViewModel m) { return ValidateAccount(device, model, m); });
            if (!_dialogs.ShowAccountEdit(edit)) return;

            edit.ApplyTo(model);
            device.Accounts.Add(model);
            _store.Save();
            LoadDevices();

            DeviceViewModel loaded = Devices.FirstOrDefault(d => ReferenceEquals(d.Model, device));
            if (loaded != null)
            {
                SelectedAccount = loaded.Users.FirstOrDefault(a => ReferenceEquals(a.Model, model))
                              ?? loaded.Users.FirstOrDefault();
            }
            Message = "已添加 SSH 用户「" + model.User + "」";
        }

        private void ShowDetails()
        {
            if (SelectedDevice == null) return;
            Device device = SelectedDevice.Model;
            SshAccount account = SelectedAccount == null ? null : SelectedAccount.Model;
            DeviceDetailsViewModel vm = new DeviceDetailsViewModel(device, account, _engine,
                delegate { _store.Save(); });
            _dialogs.ShowDetails(vm);
            _store.Save();
            LoadDevices();
            RefreshStatus();
        }

        private int UpdateHostsQuietly()
        {
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                return PrivilegedOperations.UpdateHosts();
            }
            catch { return -2; }
            finally
            {
                Mouse.OverrideCursor = null;
                _store = DeviceStore.Load();
                LoadDevices();
                RefreshStatus();
            }
        }

        private void ToggleDevice()
        {
            if (SelectedDevice == null) return;
            SelectedDevice.Enabled = !SelectedDevice.Enabled;
            Message = SelectedDevice.Enabled ? "已启用设备" : "已停用设备";
        }

        // ------------------------------------------------------------
        // SSH
        // ------------------------------------------------------------
        private void ConnectSsh()
        {
            if (SelectedDevice == null) return;
            Device d = SelectedDevice.Model;
            SshAccount account = SelectedAccount == null ? d.Accounts.FirstOrDefault() : SelectedAccount.Model;
            if (account == null) { _dialogs.ShowError("这台设备还没有 SSH 用户。"); return; }

            string host = d.Fqdn;
            if (string.IsNullOrWhiteSpace(host)) { _dialogs.ShowError("这台设备还没有主机名。"); return; }

            if (string.IsNullOrWhiteSpace(account.Alias)) account.Alias = DefaultAlias(d, account);
            if (string.IsNullOrWhiteSpace(account.Alias)) { _dialogs.ShowError("请先填写 Host 名称。"); return; }
            if (!string.IsNullOrWhiteSpace(account.User) && !DeviceStore.IsSafeToken(account.User))
            {
                _dialogs.ShowError("SSH 用户名包含不支持的字符，请先编辑该用户。");
                return;
            }
            if (!DeviceStore.IsSafeToken(account.Alias))
            {
                _dialogs.ShowError("Host 名称包含不支持的字符，请先编辑该用户。");
                return;
            }

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                int code = _engine.SshAlias(" -Alias \"" + account.Alias + "\" -HostName \"" + host + "\" -User \"" + (account.User ?? "") + "\"");
                if (code != 0)
                {
                    _dialogs.ShowError("写入 SSH 配置失败：" + (_engine.LastMessage ?? "未知错误"));
                    return;
                }
                _store.Save();
                LoadDevices();
                Process.Start("cmd.exe", "/k ssh " + account.Alias);
                Message = "已打开 SSH：" + account.Alias;
            }
            catch (Exception ex) { _dialogs.ShowError("启动 SSH 失败：\r\n" + ex.Message); }
            finally { Mouse.OverrideCursor = null; }
        }

        private static string DefaultAlias(Device d, SshAccount account)
        {
            string baseName = d.Name ?? "";
            if (!string.IsNullOrWhiteSpace(account.User)) baseName += "-" + account.User;
            return DeviceStore.DeriveAlias(baseName);
        }

        private void CopySsh()
        {
            if (SelectedDevice == null) return;
            SshAccount account = SelectedAccount == null
                ? SelectedDevice.Model.Accounts.FirstOrDefault()
                : SelectedAccount.Model;
            if (account == null) return;
            string a = string.IsNullOrWhiteSpace(account.Alias) ? DefaultAlias(SelectedDevice.Model, account) : account.Alias;
            if (string.IsNullOrWhiteSpace(a)) return;
            try
            {
                Clipboard.SetText("ssh " + a);
                _dialogs.ShowMessage("已复制：ssh " + a);
            }
            catch (Exception ex) { _dialogs.ShowError("复制失败：" + ex.Message); }
        }

        private void CopyPublicKey()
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
                    _dialogs.ShowMessage(
                        "已复制公钥：\r\n\r\n" + key + "\r\n\r\n" +
                        "在目标设备上执行：\r\n" +
                        "  mkdir -p ~/.ssh && chmod 700 ~/.ssh\r\n" +
                        "  echo '" + key + "' >> ~/.ssh/authorized_keys\r\n" +
                        "  chmod 600 ~/.ssh/authorized_keys\r\n\r\n" +
                        "注意：没有可用密钥时无法远程更新，只能通过密码登录一次或在本机控制台操作。");
                    return;
                }
                _dialogs.ShowError("本机没有找到公钥（~/.ssh/id_ed25519.pub 或 id_rsa.pub）。");
            }
            catch (Exception ex) { _dialogs.ShowError("复制失败：\r\n" + ex.Message); }
        }

        // 删除 ~/.ssh/config 中与别名同名的手写 Host 块（受管块不动，先备份）
        private void CleanupBlocks()
        {
            if (SelectedDevice == null) return;
            SshAccount account = SelectedAccount == null
                ? SelectedDevice.Model.Accounts.FirstOrDefault()
                : SelectedAccount.Model;
            if (account == null) return;
            string alias = string.IsNullOrWhiteSpace(account.Alias)
                ? DefaultAlias(SelectedDevice.Model, account)
                : account.Alias;
            if (string.IsNullOrWhiteSpace(alias)) return;

            string cfg = AppPaths.SshConfigPath;
            if (!File.Exists(cfg)) { _dialogs.ShowMessage("没有找到 SSH 配置文件。"); return; }

            try
            {
                string[] lines = File.ReadAllLines(cfg);
                var outLines = new List<string>();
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
                    _dialogs.ShowMessage("没有找到与「" + alias + "」同名的手写 Host 块。");
                    return;
                }

                File.Copy(cfg, cfg + ".rh.bak", true);
                File.WriteAllLines(cfg, outLines.ToArray(), new UTF8Encoding(false));
                _dialogs.ShowMessage("已删除 " + removed + " 个手写 Host 块（备份：" + cfg + ".rh.bak）。");
            }
            catch (Exception ex) { _dialogs.ShowError("清理失败：\r\n" + ex.Message); }
        }

        // ------------------------------------------------------------
        // 计划任务
        // ------------------------------------------------------------
        private void OpenSettings()
        {
            SettingsViewModel vm = new SettingsViewModel(_settings, _engine, _dialogs, TaskExePath);
            bool ok = _dialogs.ShowSettings(vm);

            // 设置窗口里可能执行过“立即更新 hosts”，重新加载设备与状态
            _store = DeviceStore.Load();
            LoadDevices();
            RefreshStatus();
            if (!ok)
            {
                // 取消时撤销主题预览
                ThemeManager.Apply(_settings.Theme);
                return;
            }

            // 只有计划任务相关设置变化时才需要提权；仅改主题不应弹 UAC
            bool taskChanged =
                vm.IntervalHours != _settings.IntervalHours ||
                vm.Boot != _settings.Boot ||
                vm.Logon != _settings.Logon ||
                vm.Network != _settings.Network;

            if (taskChanged && !vm.HasAnyTrigger())
            {
                _dialogs.ShowError("至少保留一个触发条件。");
                return;
            }

            vm.ApplyTo(_settings);
            _settings.Save();

            if (!taskChanged)
            {
                Message = "设置已保存";
                return;
            }

            int code = RegisterTaskCore();
            RefreshStatus();
            if (code == 0)
                _dialogs.ShowMessage("设置已保存，计划任务已更新。");
            else if (code == -1)
                _dialogs.ShowMessage("设置已保存；计划任务更新已取消（需要管理员权限）。");
            else
                _dialogs.ShowMessage("设置已保存，但计划任务更新失败，请查看日志。");
            Message = code == 0 ? "设置已保存" : "设置已保存；计划任务未更新";
        }

        private int RegisterTaskCore()
        {
            return PrivilegedOperations.RegisterTask(
                TaskExePath, _settings.IntervalHours, _settings.Boot, _settings.Logon, _settings.Network);
        }

        // ------------------------------------------------------------
        // 校验
        // ------------------------------------------------------------
        // 设备级：hosts 别名全局唯一；主机名在设备之间唯一
        private string ValidateDevice(Device target, DeviceEditViewModel m)
        {
            string normalized;
            string fmt = DeviceStore.ValidateExtra(m.Extra, out normalized);
            if (!string.IsNullOrEmpty(fmt)) return fmt;

            var msgs = new List<string>();
            string hostname = (m.Hostname ?? "").Trim();
            string[] extras = DeviceStore.SplitNames(normalized);

            if (!string.IsNullOrEmpty(hostname) && !DeviceStore.IsSafeToken(hostname))
                msgs.Add("主机名只能包含字母、数字、点、下划线、连字符");

            foreach (string e in extras)
            {
                if (!DeviceStore.IsSafeToken(e))
                    msgs.Add("别名 " + e + " 只能包含字母、数字、点、下划线、连字符");
                if (string.Equals(e, hostname, StringComparison.OrdinalIgnoreCase))
                    msgs.Add("别名 " + e + " 与自己的主机名重复");
            }

            foreach (Device d in _store.Devices)
            {
                if (ReferenceEquals(d, target)) continue;

                if (!string.IsNullOrEmpty(hostname)
                    && string.Equals(d.Hostname, hostname, StringComparison.OrdinalIgnoreCase))
                {
                    msgs.Add("主机名 " + hostname + " 已被设备「" + d.Name + "」使用");
                }

                if (!string.IsNullOrEmpty(hostname) && NameInExtras(d, hostname))
                    msgs.Add("主机名 " + hostname + " 与其他设备的别名重复");

                foreach (string e in extras)
                {
                    if (string.Equals(d.Hostname, e, StringComparison.OrdinalIgnoreCase) || NameInExtras(d, e))
                        msgs.Add("别名 " + e + " 与其他设备「" + d.Name + "」重复");
                }
            }

            return string.Join("\r\n", msgs.Distinct().ToArray());
        }

        // 用户级：同一设备内登录名唯一；Host 名称全局唯一
        private string ValidateAccount(Device device, SshAccount target, AccountEditViewModel m)
        {
            var msgs = new List<string>();
            string user = (m.User ?? "").Trim();
            string alias = (m.Alias ?? "").Trim();
            if (user.Length == 0) msgs.Add("SSH 用户不能为空");

            string effectiveAlias = alias.Length == 0
                ? DeviceStore.DeriveAlias((device.Name ?? "") + "-" + user)
                : alias;
            if (string.IsNullOrWhiteSpace(effectiveAlias)) msgs.Add("Host 名称不能为空");
            if (user.Length > 0 && !DeviceStore.IsSafeToken(user))
                msgs.Add("SSH 用户名只能包含字母、数字、点、下划线、连字符");
            if (!string.IsNullOrWhiteSpace(effectiveAlias) && !DeviceStore.IsSafeToken(effectiveAlias))
                msgs.Add("Host 名称只能包含字母、数字、点、下划线、连字符");

            foreach (Device d in _store.Devices)
            {
                foreach (SshAccount a in d.Accounts)
                {
                    if (ReferenceEquals(a, target)) continue;

                    if (ReferenceEquals(d, device) && DeviceStore.SameUser(a.User, user))
                        msgs.Add("该设备上已存在 SSH 用户 " + user);

                    if (!string.IsNullOrWhiteSpace(effectiveAlias)
                        && string.Equals(a.Alias, effectiveAlias, StringComparison.OrdinalIgnoreCase))
                        msgs.Add("Host 名称 " + effectiveAlias + " 已与其他用户重复");
                }
            }

            return string.Join("\r\n", msgs.Distinct().ToArray());
        }

        private static bool NameInExtras(Device d, string name)
        {
            return DeviceStore.SplitNames(d.Extra).Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
        }

        private Device FindDevice(string name, string fqdn, string ip)
        {
            foreach (Device d in _store.Devices)
            {
                if (!string.IsNullOrEmpty(fqdn) && string.Equals(d.Hostname, fqdn, StringComparison.OrdinalIgnoreCase)) return d;
                if (!string.IsNullOrEmpty(ip) && string.Equals(d.LastIp, ip, StringComparison.OrdinalIgnoreCase)) return d;
                if (!string.IsNullOrEmpty(name) && string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)) return d;
            }
            return null;
        }

        private static string ServicesFromPorts(string ports)
        {
            var names = new List<string>();
            if (!string.IsNullOrWhiteSpace(ports))
            {
                foreach (string p in ports.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    switch (p.Trim())
                    {
                        case "22": names.Add("SSH"); break;
                        case "139": names.Add("NetBIOS"); break;
                        case "445": names.Add("SMB"); break;
                        case "3389": names.Add("RDP"); break;
                        case "5900": names.Add("VNC"); break;
                        case "5985": names.Add("WinRM"); break;
                        case "5986": names.Add("WinRM-TLS"); break;
                    }
                }
            }
            return string.Join(",", names.ToArray());
        }

        // ------------------------------------------------------------
        // 日志
        // ------------------------------------------------------------
        private void RefreshLog()
        {
            LogText = Tail(AppPaths.LogPath, 200);
        }

        private void OpenLog()
        {
            try { Directory.CreateDirectory(AppPaths.LogDir); } catch { }
            OpenWithNotepad(AppPaths.LogPath);
        }

        private void ClearLog()
        {
            int code = PrivilegedOperations.ClearLog();
            if (code != 0)
            {
                _dialogs.ShowError("清空日志需要管理员权限。");
                return;
            }
            RefreshLog();
            Message = "日志已清空";
        }

        private void OpenWithNotepad(string path)
        {
            try
            {
                if (!File.Exists(path)) File.WriteAllText(path, "");
                Process.Start("notepad.exe", "\"" + path + "\"");
            }
            catch (Exception ex) { _dialogs.ShowError("打开失败：\r\n" + ex.Message); }
        }

        private void CopyState()
        {
            var sb = new StringBuilder();
            sb.AppendLine("任务状态：" + BadgeText);
            sb.AppendLine("自动更新：" + AutoText);
            sb.AppendLine("更新间隔：" + IntervalText);
            sb.AppendLine("最近运行：" + LastRunText);
            sb.AppendLine(CountText);
            foreach (DeviceViewModel d in Devices)
            {
                sb.AppendLine((d.Enabled ? "[x] " : "[ ] ") + d.Name + "  " + d.Hostname + "  " + d.LastIp
                              + "  aliases=" + d.Extra + "  " + d.LastResult);
                foreach (SshAccountViewModel a in d.Users)
                    sb.AppendLine("      user=" + a.User + "  host=" + a.Alias + "  " + a.AuthText);
            }
            if (Inventory.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("局域网设备清单（只读，不参与管理）：");
                foreach (DeviceViewModel d in Inventory)
                    sb.AppendLine("  " + d.Name + "  " + d.Hostname + "  " + d.LastIp
                                  + "  mac=" + d.Model.Mac + "  services=" + d.ServicesText
                                  + "  " + d.InventoryStatusText);
            }
            if (!string.IsNullOrEmpty(LogText)) sb.AppendLine().AppendLine(LogText);
            try { Clipboard.SetText(sb.ToString()); Message = "已复制到剪贴板"; }
            catch (Exception ex) { _dialogs.ShowError("复制失败：" + ex.Message); }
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

        private static string StateText(string state)
        {
            switch ((state ?? "").ToLowerInvariant())
            {
                case "ready": return "就绪";
                case "running": return "运行中";
                case "queued": return "排队中";
                case "disabled": return "已暂停";
                default: return state;
            }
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
