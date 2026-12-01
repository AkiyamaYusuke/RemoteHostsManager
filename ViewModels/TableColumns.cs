using System;
using System.Windows;

namespace RemoteHosts
{
    // 表格列宽。表头和每个设备行的 ColumnDefinition 都绑定到同一份数据，
    // 拖动表头列边界时所有行同步变宽/变窄。
    internal sealed class TableColumns : ObservableObject
    {
        private GridLength _device = new GridLength(1.7, GridUnitType.Star);
        private GridLength _user = new GridLength(110);
        private GridLength _host = new GridLength(160);
        private GridLength _status = new GridLength(90);
        private GridLength _alias = new GridLength(160);
        private GridLength _hostname = new GridLength(1.8, GridUnitType.Star);
        private GridLength _ip = new GridLength(1.5, GridUnitType.Star);
        private GridLength _detail = new GridLength(4.4, GridUnitType.Star);

        public GridLength Device { get { return _device; } set { Set(ref _device, value); } }
        public GridLength User { get { return _user; } set { Set(ref _user, value); } }
        public GridLength Host { get { return _host; } set { Set(ref _host, value); } }
        public GridLength Status { get { return _status; } set { Set(ref _status, value); } }
        public GridLength Alias { get { return _alias; } set { Set(ref _alias, value); } }
        public GridLength Hostname { get { return _hostname; } set { Set(ref _hostname, value); } }
        public GridLength Ip { get { return _ip; } set { Set(ref _ip, value); } }
        public GridLength Detail { get { return _detail; } set { Set(ref _detail, value); } }
    }
}
