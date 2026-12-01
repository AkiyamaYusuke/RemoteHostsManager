using System;

namespace RemoteHosts
{
    // 用户：某台设备上的一个 SSH 登录账号。
    // Host 名称和认证状态都是该账号专属的，不能跨用户共享。
    internal sealed class SshAccount
    {
        public string User = "";
        public string Alias = "";     // ~/.ssh/config 里的 Host 名称
        public string SshAuth = "";   // ok / denied / nokey / ...
        public string SshErr = "";
    }
}
