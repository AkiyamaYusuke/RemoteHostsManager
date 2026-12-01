using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RemoteHosts
{
    // 主题化文件夹选择器：替代 WinForms FolderBrowserDialog
    public partial class FolderPickerWindow : Window
    {
        public sealed class FolderEntry
        {
            public string Name { get; set; }
            public string FullPath { get; set; }
        }

        private string _currentPath = "";
        private bool _suppressDrive;

        public FolderPickerWindow()
        {
            InitializeComponent();
            SourceInitialized += delegate { ThemeManager.ApplyWindowChrome(this); };
        }

        public string SelectedPath { get; private set; }

        internal static string Pick(Window owner, string initial)
        {
            var w = new FolderPickerWindow();
            if (owner != null && owner.IsVisible)
            {
                w.Owner = owner;
                w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            w.Init(initial);
            return w.ShowDialog() == true ? w.SelectedPath : null;
        }

        private void Init(string initial)
        {
            _suppressDrive = true;
            DriveBox.Items.Clear();
            foreach (DriveInfo d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed &&
                        d.DriveType != DriveType.Removable &&
                        d.DriveType != DriveType.Network) continue;
                    DriveBox.Items.Add(d.RootDirectory.FullName);
                }
                catch { }
            }
            _suppressDrive = false;
            if (DriveBox.Items.Count > 0) DriveBox.SelectedIndex = 0;

            _currentPath = Normalize(initial);
            if (!Directory.Exists(_currentPath))
                _currentPath = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            Navigate(_currentPath);
        }

        private string Normalize(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path))
                    return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                path = Environment.ExpandEnvironmentVariables(path.Trim());
                return Path.GetFullPath(path);
            }
            catch
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            }
        }

        private void Navigate(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            path = Normalize(path);
            if (!Directory.Exists(path))
            {
                ErrorText.Text = "目录不存在：" + path;
                return;
            }

            var entries = new List<FolderEntry>();
            try
            {
                foreach (string dir in Directory.GetDirectories(path))
                {
                    try
                    {
                        var di = new DirectoryInfo(dir);
                        if ((di.Attributes & FileAttributes.System) != 0) continue;
                        entries.Add(new FolderEntry { Name = di.Name, FullPath = dir });
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                ErrorText.Text = "无法读取目录：" + ex.Message;
                return;
            }

            entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            FolderList.ItemsSource = entries;
            _currentPath = path;
            PathBox.Text = path;
            ErrorText.Text = "";

            string root = Path.GetPathRoot(path);
            _suppressDrive = true;
            foreach (object item in DriveBox.Items)
            {
                if (string.Equals((string)item, root, StringComparison.OrdinalIgnoreCase))
                {
                    DriveBox.SelectedItem = item;
                    break;
                }
            }
            _suppressDrive = false;
        }

        private void PathBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                Navigate(PathBox.Text);
                e.Handled = true;
            }
        }

        private void DriveBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressDrive) return;
            string root = DriveBox.SelectedItem as string;
            if (!string.IsNullOrEmpty(root)) Navigate(root);
        }

        private void Up_Click(object sender, RoutedEventArgs e)
        {
            DirectoryInfo parent = null;
            try { parent = Directory.GetParent(_currentPath); } catch { }
            if (parent != null) Navigate(parent.FullName);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Navigate(_currentPath);
        }

        private void FolderList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var entry = FolderList.SelectedItem as FolderEntry;
            if (entry != null) Navigate(entry.FullPath);
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            SelectedPath = _currentPath;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
