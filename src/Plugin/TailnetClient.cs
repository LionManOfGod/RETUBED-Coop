using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace RetubedCoop
{
    internal static class TailnetClient
    {
        private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale");
        private static readonly string Tray = Path.Combine(Folder, "tailscale-ipn.exe");
        private static readonly string Cli = Path.Combine(Folder, "tailscale.exe");
        private const string Download = "https://tailscale.com/docs/install/windows";
        private const string Package = "tailscale-setup-1.106.6.exe";
        private const string Digest = "91D41E542CF8869F071E3C7CC6D4B932FC7003D32D23E61A092CFCDDEA047045";
        internal static bool Installed => Path.IsPathRooted(Folder) && File.Exists(Tray);

        internal sealed class Result
        {
            internal readonly PrivateRoom Room;
            internal readonly string Message;
            internal Result(string message, PrivateRoom room = null) { Message = message; Room = room; }
        }

        private static ProcessStartInfo Child(string path)
        {
            var info = new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Folder };
            foreach (string key in Environment.GetEnvironmentVariables().Keys)
                if (key.Equals("RECOMPLAUNCHER_DATA",StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("RETUBED_",StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("DOORSTOP",StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("BEPINEX",StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith("MONO_",StringComparison.OrdinalIgnoreCase))
                    info.EnvironmentVariables.Remove(key);
            return info;
        }

        internal static Result Run(bool open, bool installed)
        {
            try
            {
                if (!open) return Status();
                if (installed != Installed) return new Result("App changed. Try again.");
                if (installed)
                {
                    using var tray = Process.Start(Child(Tray));
                    return new Result("Sign in from the Windows tray.");
                }
                string setup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", Package);
                if (Path.IsPathRooted(setup) && File.Exists(setup) &&
                    (File.GetAttributes(setup) & FileAttributes.ReparsePoint) == 0)
                {
                    using var file = File.Open(setup,FileMode.Open,FileAccess.Read,FileShare.Read);
                    using var sha = SHA256.Create();
                    if (file.Length == 1105992 && BitConverter.ToString(sha.ComputeHash(file)).Replace("-","") == Digest)
                    {
                        using var installer = Process.Start(new ProcessStartInfo(setup)
                            { UseShellExecute = true, WorkingDirectory = Environment.SystemDirectory });
                        return new Result("Finish Windows setup and sign in.");
                    }
                }
                using var browser = Process.Start(new ProcessStartInfo(Download) { UseShellExecute = true });
                return new Result("Install from the browser, then sign in.");
            }
            catch (Exception)
            {
                return new Result(open ? "Open Tailscale from Windows." : "Check Tailscale in Windows.");
            }
        }

        private static async Task<string> Read(StreamReader reader, int limit)
        {
            var buffer = new char[4096];
            var text = new StringBuilder();
            try
            {
                int count;
                while ((count = await reader.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false)) != 0)
                {
                    if (text.Length + count > limit) return null;
                    text.Append(buffer,0,count);
                }
                return text.ToString();
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException ||
                ex is DecoderFallbackException) { return null; }
        }

        private static Result Status()
        {
            if (!Path.IsPathRooted(Folder) || !File.Exists(Cli)) return new Result("Install Tailscale and sign in first.");
            var info = Child(Cli);
            info.Arguments = "status --json";
            info.CreateNoWindow = info.RedirectStandardOutput = info.RedirectStandardError = true;
            info.StandardOutputEncoding = new UTF8Encoding(false,true);
            using var process = Process.Start(info);
            using var stdout = process.StandardOutput;
            using var stderr = process.StandardError;
            var output = Read(stdout,TailnetStatus.MaxCharacters);
            var error = Read(stderr,65536);
            if (!process.WaitForExit(6000))
            {
                if (!process.HasExited) process.Kill();
                return new Result("Tailscale timed out. Try again.");
            }
            if (process.ExitCode != 0 || !Task.WaitAll(new Task[] { output,error },1000) || error.Result == null)
                return new Result("Check Tailscale and sign in.");
            TailnetStatus.TryParse(output.Result,out var room,out var message);
            return new Result(message,room);
        }
    }
}
