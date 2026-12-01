using System;
using System.Collections.Generic;

namespace RemoteHosts
{
    // UI/ViewModel 只依赖这个接口，具体实现可替换（原生 / 未来的其他实现）
    internal interface IEngine
    {
        int Update();
        string TaskStatus();
        int RegisterTask(string args);
        int UnregisterTask();
        string DiscoverLines();
        string DiscoverLines(IProgress<string> progress);
        string InventoryLines();
        string InventoryLines(IProgress<string> progress);
        int SshAlias(string args);
        string Details(string args);
        List<string> ListSshUsers(string target, string user);
        string ProbeAuth(string target, string user, out string error, out string os, out string kernel);
        void SetTaskEnabled(bool enabled);
        string LastMessage { get; }
    }

    internal static class EngineHost
    {
        public static IEngine Current = new NativeEngineService();
    }
}
