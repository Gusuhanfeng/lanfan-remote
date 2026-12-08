using System;
using System.IO;
using System.Threading;
class InstallStub {
    static int Main(string[] args) {
        if (args.Length > 0 && args[0] == "--hold") {
            File.WriteAllText(args[1], "ready");
            Thread.Sleep(Int32.Parse(args[2]));
            File.WriteAllText(args[3], DateTime.UtcNow.Ticks.ToString());
        } else if (args.Length > 0 && args[0] == "--tamper") {
            Thread.Sleep(Int32.Parse(args[2]));
            File.AppendAllText(args[1], "changed-during-handoff");
            File.WriteAllText(args[3], "changed");
        } else {
            File.WriteAllText(Environment.GetEnvironmentVariable("LANFAN_STUB_LOG"), DateTime.UtcNow.Ticks + "\n" + String.Join("\n", args));
        }
        return 0;
    }
}
