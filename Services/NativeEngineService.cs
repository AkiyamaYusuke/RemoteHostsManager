namespace RemoteHosts
{
    // 把原生静态引擎适配成 IEngine
    internal sealed class NativeEngineService : IEngine
    {
        public int Update() { return NativeEngine.Update(); }
        public string TaskStatus() { return NativeEngine.TaskStatus(); }
        public int RegisterTask(string args) { return NativeEngine.RegisterTask(args); }
        public int UnregisterTask() { return NativeEngine.UnregisterTask(); }
        public string DiscoverLines() { return NativeEngine.DiscoverLines(); }
        public string DiscoverLines(System.IProgress<string> progress) { return NativeEngine.DiscoverLines(progress); }
        public string InventoryLines() { return NativeEngine.InventoryLines(); }
        public string InventoryLines(System.IProgress<string> progress) { return NativeEngine.InventoryLines(progress); }
        public int SshAlias(string args) { return NativeEngine.SshAlias(args); }
        public string Details(string args) { return NativeEngine.Details(args); }
        public System.Collections.Generic.List<string> ListSshUsers(string target, string user)
        {
            return NativeEngine.ListSshUsers(target, user);
        }
        public string ProbeAuth(string target, string user, out string error, out string os, out string kernel)
        {
            return NativeEngine.ProbeAuth(target, user, out error, out os, out kernel);
        }
        public void SetTaskEnabled(bool enabled) { NativeEngine.SetTaskEnabled(enabled); }
        public string LastMessage { get { return NativeEngine.LastMessage; } }
    }
}
