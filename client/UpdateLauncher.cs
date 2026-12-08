using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace RemoteLink {
public static class UpdateHandoff {
    public static string Quote(string text) {
        var result = new StringBuilder("\""); int slashes = 0;
        foreach (char c in text) {
            if (c == '\\') { slashes++; continue; }
            if (c == '"') { result.Append('\\', slashes * 2 + 1); result.Append(c); slashes = 0; continue; }
            result.Append('\\', slashes); slashes = 0; result.Append(c);
        }
        result.Append('\\', slashes * 2); result.Append('"'); return result.ToString();
    }
    static void VerifyFile(string file, string expected) {
        if (!Regex.IsMatch(expected ?? "", "^[a-f0-9]{64}$")) throw new Exception("更新校验信息无效。");
        using (var input = File.OpenRead(file)) using (var hash = SHA256.Create()) {
            if (BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant() != expected)
                throw new Exception("更新文件校验失败，未启动安装。请重新下载。");
        }
    }
    public static int Launch(int parentId, long expectedStart, string installer, string directory, string sha256, int timeoutMs = 30000) {
        installer = Path.GetFullPath(installer); directory = Path.GetFullPath(directory);
        if (String.Equals(directory.TrimEnd('\\'), Path.GetPathRoot(directory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) throw new Exception("请选择独立的安装文件夹。");
        if (!String.Equals(Path.GetExtension(installer), ".exe", StringComparison.OrdinalIgnoreCase)) throw new Exception("更新文件类型错误。");
        VerifyFile(installer, sha256);
        Process parent = null;
        try { parent = Process.GetProcessById(parentId); } catch (ArgumentException) { }
        if (parent != null) using (parent) {
            if (!parent.HasExited) {
                if (parent.StartTime.ToUniversalTime().Ticks != expectedStart || !String.Equals(parent.MainModule.FileName, Path.Combine(directory, "RemoteLink.exe"), StringComparison.OrdinalIgnoreCase))
                    throw new Exception("更新进程身份不匹配，未启动安装。");
                if (!parent.WaitForExit(timeoutMs)) throw new Exception("澜翻远程尚未完全退出。请正常退出所有窗口，再重新安装；没有强制结束任何程序。");
            }
        }
        VerifyFile(installer, sha256);
        var start = new ProcessStartInfo(installer, "/SP- /NORESTART /CURRENTUSER /DIR=" + Quote(directory.TrimEnd(Path.DirectorySeparatorChar))) { UseShellExecute = true };
        using (var setup = Process.Start(start)) {
            if (setup == null) throw new Exception("无法启动安装器，请手动重新安装。");
            return setup.Id;
        }
    }
    [STAThread]
    public static int Main(string[] args) {
        try {
            if (args.Length != 5) throw new Exception("更新启动参数不完整。");
            Launch(Int32.Parse(args[0], CultureInfo.InvariantCulture), Int64.Parse(args[1], CultureInfo.InvariantCulture), args[2], args[3], args[4]);
            return 0;
        } catch (Exception ex) { MessageBox.Show(ex.Message, "澜翻远程更新", MessageBoxButtons.OK, MessageBoxIcon.Warning); return 1; }
    }
}
}
