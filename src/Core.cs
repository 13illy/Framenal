// Framenal core: the parts shared by the Windows app (WinForms, built with csc) and the Linux app (Avalonia).
// No UI references here, and C# 5 syntax only, so Windows' built-in compiler can build it too.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Framenal
{
    static class Os
    {
        public static bool IsUnix
        {
            get
            {
                var p = Environment.OSVersion.Platform;
                return p == PlatformID.Unix || p == PlatformID.MacOSX;
            }
        }

        // Finds a program on PATH, or null.
        public static string FindOnPath(string name)
        {
            var path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in path.Split(Path.PathSeparator))
            {
                if (dir.Length == 0) continue;
                try
                {
                    var f = Path.Combine(dir, name);
                    if (File.Exists(f)) return f;
                }
                catch { }
            }
            return null;
        }
    }

    class QuickCommand
    {
        public string Label;
        public string Command;
        public bool Confirm;
        public bool InWindow;
    }

    static class QuickCommands
    {
        public const string Default =
@"# Framenal quick commands - one per line:   Label | command
# Put ! before the label to ask ""are you sure?"" first.
# Put > before the label to run it in its own terminal window
#   (needed for sudo, password prompts, or live programs like top).
# Edit list in Framenal opens this file; the buttons update when you save.

Who / uptime | echo ""$(whoami)@$(hostname) - up $(uptime -p)""
Battery | for b in /sys/class/power_supply/*; do echo ""$(basename $b): $(cat $b/capacity 2>/dev/null)% $(cat $b/status 2>/dev/null)""; done
Temperatures | for z in /sys/class/thermal/thermal_zone*; do echo ""$(cat $z/type): $(( $(cat $z/temp) / 1000 )) C""; done
Disk space | df -h / /home
Memory | free -h
Top CPU processes | ps -eo pid,pcpu,pmem,etime,comm --sort=-pcpu | head -15
Network addresses | ip -brief addr
SteamOS version | cat /etc/os-release
Recent system log | journalctl -n 60 --no-pager
> Live process monitor | top
!> Reboot headset | sudo reboot
";

        // The default file with the platform's line endings.
        public static string DefaultFileText()
        {
            var t = Default.Replace("\r\n", "\n");
            return Os.IsUnix ? t : t.Replace("\n", "\r\n");
        }

        // Reads commands.txt, writing the default list first if there isn't one.
        public static List<QuickCommand> Load(string path)
        {
            if (!File.Exists(path)) File.WriteAllText(path, DefaultFileText());
            return File.ReadAllLines(path).Select(Parse).Where(q => q != null).ToList();
        }

        // Adds one command to the end of the list. Returns null, or what to tell the user.
        public static string Add(string path, string name, string command, bool confirm, bool inWindow)
        {
            name = (name ?? "").Replace("|", "/").Trim().TrimStart('!', '>', '#', ' ');
            command = (command ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (name.Length == 0) return L.T("Give it a name.");
            if (command.Length == 0) return L.T("Paste or type the command.");
            string nl = Os.IsUnix ? "\n" : "\r\n";
            try
            {
                string existing = File.Exists(path) ? File.ReadAllText(path) : DefaultFileText();
                File.WriteAllText(path, existing.TrimEnd('\r', '\n') + nl + (confirm ? "!" : "") + (inWindow ? ">" : "") + name + " | " + command + nl);
            }
            catch (Exception ex) { return L.F("Couldn't save it: {0}", ex.Message); }
            return null;
        }

        public static QuickCommand Parse(string raw)
        {
            if (raw == null) return null;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) return null;
            int bar = line.IndexOf('|');
            if (bar <= 0 || bar == line.Length - 1) return null;
            var qc = new QuickCommand();
            var label = line.Substring(0, bar).Trim();
            while (label.Length > 0 && (label[0] == '!' || label[0] == '>' || label[0] == ' '))
            {
                if (label[0] == '!') qc.Confirm = true;
                if (label[0] == '>') qc.InWindow = true;
                label = label.Substring(1);
            }
            qc.Label = label.Trim();
            qc.Command = line.Substring(bar + 1).Trim();
            if (qc.Label.Length == 0 || qc.Command.Length == 0) return null;
            return qc;
        }
    }

    // Decides whether a command needs a real terminal, so it should open in its own window.
    static class TtyDetect
    {
        static readonly Regex Quoted = new Regex("'[^']*'|\"(?:\\\\.|[^\"\\\\])*\"");
        static readonly Regex Separators = new Regex(@"(\|\||&&|;|\||\$\(|\(|\n)");
        static readonly Regex Assignment = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*=");
        static readonly HashSet<string> SepTokens = new HashSet<string> { "||", "&&", ";", "|", "$(", "(", "\n" };

        // Programs that take over the screen or read keys directly.
        static readonly HashSet<string> FullScreen = new HashSet<string>
        {
            "top", "htop", "btop", "atop", "nvtop", "iotop", "vi", "vim", "nvim", "nano", "emacs", "micro",
            "less", "more", "man", "tmux", "screen", "watch", "mc", "ranger", "nmtui", "alsamixer"
        };
        // Programs that are interactive when started with no arguments.
        static readonly HashSet<string> Repls = new HashSet<string>
        {
            "python", "python3", "bash", "sh", "zsh", "fish", "node", "irb", "lua", "sqlite3", "mysql", "psql", "bc"
        };
        static readonly HashSet<string> Shells = new HashSet<string> { "bash", "sh", "zsh" };

        // Words that just wrap the real command.
        static readonly HashSet<string> Wrappers = new HashSet<string> { "time", "nice", "nohup", "env", "exec", "command" };

        static readonly Regex NeedsTtyOutput = new Regex(
            @"a terminal is required|no tty present|not a tty|not a terminal|no terminal to ask|" +
            @"inappropriate ioctl for device|error opening terminal|term environment variable not set|" +
            @"must be run (from|in) a terminal|(needs|requires) a terminal|input device is not a tty",
            RegexOptions.IgnoreCase);

        // Returns why the command needs a terminal, or null if it can run in the output pane.
        public static string Reason(string command)
        {
            string s = Quoted.Replace(command ?? "", "Q");
            string prevSep = "";
            foreach (var part in Separators.Split(s))
            {
                if (SepTokens.Contains(part)) { prevSep = part; continue; }
                var words = part.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                                .Where(w => !Assignment.IsMatch(w)).ToList();
                while (words.Count > 0 && Wrappers.Contains(words[0])) words.RemoveAt(0);
                if (words.Count == 0) continue;
                string w0 = words[0].Substring(words[0].LastIndexOf('/') + 1);

                if (w0 == "sudo" && !words.Contains("-n") && !words.Contains("--non-interactive"))
                    return L.T("sudo asks for your password");
                if (w0 == "su" || w0 == "passwd") return L.F("{0} asks for a password", w0);
                if (FullScreen.Contains(w0)) return L.F("{0} needs a full terminal", w0);
                if (prevSep == "|" && Shells.Contains(w0) && !words.Contains("-c"))
                    return L.F("scripts piped into {0} often ask questions", w0);
                if (w0 == "ssh" && words.Count <= 2) return L.T("ssh opens an interactive login");
                if (w0 == "distrobox" && words.Count > 1 && words[1] == "enter" && !words.Contains("--"))
                    return L.T("distrobox enter opens a shell");
                if (Repls.Contains(w0) && words.Count == 1) return L.F("{0} is interactive", w0);
                prevSep = "";
            }
            return null;
        }

        // True if a line of output says the program stopped because there was no terminal.
        public static bool OutputSaysNeedsTty(string line)
        {
            return line != null && NeedsTtyOutput.IsMatch(line);
        }
    }

    class FindResult { public string Name; public string Ip; public bool PortOpen; }

    class PcResult
    {
        public List<string[]> Lines = new List<string[]>();
        public bool Ok;
        public string Hint;
    }

    // Everything Framenal does with ssh, ssh-keygen and ~/.ssh/config.
    static class Ssh
    {
        public const string Alias = "frame";
        // Framenal's own key, so it never touches (or shares) the user's main SSH key.
        public const string KeyName = "framenal_ed25519";

        public static readonly Regex AnsiCodes = new Regex(@"\x1B\[[0-9;?]*[A-Za-z]|\x1B\][^\x07]*\x07");

        const string BlockStart = "# >>> Framenal >>>";
        const string BlockEnd = "# <<< Framenal <<<";
        static readonly Regex HostOrMatch = new Regex(@"^\s*(Host|Match)\s", RegexOptions.IgnoreCase);
        static readonly Regex FrameHost = new Regex(@"^\s*Host\s+frame\s*$", RegexOptions.IgnoreCase);
        // The line that says why ssh gave up, when it isn't the last one ("Permission denied" follows it).
        static readonly Regex Telling = new Regex(@"are too open|bad owner or permissions|" + KeyChanged, RegexOptions.IgnoreCase);
        // ssh's warning when the headset's host key isn't the one it saw before (reset, reinstalled, or another Frame).
        public const string KeyChanged = "IDENTIFICATION HAS CHANGED";

        // A host name, IP address or user@host. Never starts with "-", so ssh can't read it as an option.
        static readonly Regex SafeHost = new Regex(@"^[A-Za-z0-9_.@:%\[\]][A-Za-z0-9_.@:%\[\]-]*$");

        public static bool IsSafeHost(string h)
        {
            return h != null && h.Length <= 255 && SafeHost.IsMatch(h);
        }

        static string Tool(string name)
        {
            if (Os.IsUnix) return Os.FindOnPath(name);
            var p = Path.Combine(Environment.SystemDirectory, @"OpenSSH\" + name + ".exe");
            return File.Exists(p) ? p : Os.FindOnPath(name + ".exe"); // OpenSSH installed elsewhere (its own installer, winget)
        }

        // The ssh program to run: the full path when we know it, otherwise its bare name.
        public static string SshPath()
        {
            return Tool("ssh") ?? (Os.IsUnix ? "ssh" : "ssh.exe");
        }

        public static string SshDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh"); }
        }

        // Quote one argument using the Windows command-line rules. ssh.exe parses with them, and .NET on Linux
        // splits ProcessStartInfo.Arguments with the same rules, so this is right on both.
        public static string QuoteArg(string s)
        {
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in s)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { sb.Append('\\', slashes * 2 + 1); sb.Append('"'); slashes = 0; continue; }
                sb.Append('\\', slashes);
                slashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        // Arguments that run one command on the headset with no terminal and no password prompt.
        public static string BatchArgs(string host, string command, int timeoutSec)
        {
            return "-T -o BatchMode=yes -o ConnectTimeout=" + timeoutSec + " -- " + QuoteArg(host) + " " + QuoteArg(command);
        }

        public static int RunQuiet(string exe, string args, out string output)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using (var p = Process.Start(psi))
            {
                p.StandardInput.Close();
                var err = p.StandardError.ReadToEndAsync();
                string o = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); } catch { }
                    output = "timed out";
                    return -1;
                }
                output = (o + err.Result).Trim();
                return p.ExitCode;
            }
        }

        public static bool TestLogin(string host, out string detail)
        {
            detail = "";
            try
            {
                string output;
                int code = RunQuiet(SshPath(),
                    "-T -o BatchMode=yes -o ConnectTimeout=6 -o StrictHostKeyChecking=accept-new " +
                    "-- " + QuoteArg(host) + " " + QuoteArg("echo frame-ok"), out output);
                bool ok = code == 0 && output.Contains("frame-ok");
                if (!ok)
                {
                    var lines = output.Trim().Split('\n');
                    detail = (lines.FirstOrDefault(l => Telling.IsMatch(l)) ?? lines[lines.Length - 1]).Trim(' ', '@', '\r');
                }
                return ok;
            }
            catch (Exception ex)
            {
                detail = ex.Message;
                return false;
            }
        }

        // Asks ssh which real host name and port a shortcut (e.g. "frame") points at. Null name if it can't.
        public static void ResolveTarget(string host, out string name, out int port)
        {
            name = null;
            port = 22;
            if (!IsSafeHost(host)) return;
            string output, n = host, ps = "22";
            try
            {
                if (RunQuiet(SshPath(), "-G -- " + QuoteArg(host), out output) == 0)
                {
                    foreach (var raw in output.Split('\n'))
                    {
                        var line = raw.Trim();
                        if (line.StartsWith("hostname ")) n = line.Substring(9).Trim();
                        else if (line.StartsWith("port ")) ps = line.Substring(5).Trim();
                    }
                }
            }
            catch { }
            int p;
            name = n;
            port = int.TryParse(ps, out p) ? p : 22;
        }

        // ---------- network ----------

        static IPAddress Lookup(string host)
        {
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip)) return ip;
            try
            {
                var addrs = Dns.GetHostAddresses(host);
                return addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.FirstOrDefault();
            }
            catch { return null; }
        }

        // True if the host name resolves and something answers on the port.
        public static bool Reachable(string host, int port, int timeoutMs)
        {
            var ip = Lookup(host);
            return ip != null && PortOpen(ip, port, timeoutMs);
        }

        public static bool PortOpen(IPAddress ip, int port, int timeoutMs)
        {
            try
            {
                using (var c = new TcpClient(ip.AddressFamily))
                {
                    var ar = c.BeginConnect(ip, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                    c.EndConnect(ar);
                    return true;
                }
            }
            catch { return false; }
        }

        // The names to try for what the user typed in setup: "frame" also tries "frame.local", and the reverse.
        public static List<string> SearchNames(string input)
        {
            var names = new List<string> { input };
            IPAddress tmp;
            if (!IPAddress.TryParse(input, out tmp) && !input.Contains(".")) names.Add(input + ".local");
            if (input.Equals("frame.local", StringComparison.OrdinalIgnoreCase)) names.Add("frame");
            return names;
        }

        // Two Frames on one network can't both be "frame": the second answers as frame-2, and so on. Asks for them all at
        // once and returns every one that answers SSH. "frame" gets as long as it needs; the rest 1.5 s more.
        public static List<FindResult> FindFrames()
        {
            var tasks = new[] { "frame", "frame-2", "frame-3", "frame-4", "frame-5" }
                .Select(n => Task.Factory.StartNew(() => FindHost(SearchNames(n + ".local")))).ToArray();
            try { tasks[0].Wait(); } catch (AggregateException) { }
            try { Task.WaitAll(tasks, 1500); } catch (AggregateException) { }
            return tasks.Where(t => t.Status == TaskStatus.RanToCompletion && t.Result.Ip != null && t.Result.PortOpen)
                        .Select(t => t.Result).GroupBy(r => r.Ip).Select(g => g.First()).ToList();
        }

        public static FindResult FindHost(List<string> names)
        {
            var r = new FindResult();
            foreach (var n in names)
            {
                var ip = Lookup(n);
                if (ip == null) continue;
                r.Name = n;
                r.Ip = ip.ToString();
                r.PortOpen = PortOpen(ip, 22, 3000);
                if (r.PortOpen) return r;
            }
            return r;
        }

        // ---------- setting up this computer ----------

        // Checks the ssh client, makes a key if there isn't one, and writes the "frame" shortcut.
        public static PcResult PreparePc(string hostName)
        {
            var r = new PcResult();
            string ssh = Tool("ssh");
            string keygen = Tool("ssh-keygen");
            if (ssh == null || keygen == null)
            {
                if (Os.IsUnix)
                {
                    r.Lines.Add(new[] { "fail", L.T("The SSH client (OpenSSH) isn't installed.") });
                    r.Hint = L.T("Install it with your package manager, for example:  sudo apt install openssh-client  " +
                             "(Debian/Ubuntu),  sudo dnf install openssh-clients  (Fedora) or  sudo pacman -S openssh  (Arch). " +
                             "Then click the button again.");
                }
                else
                {
                    r.Lines.Add(new[] { "fail", L.T("OpenSSH Client isn't installed on this PC.") });
                    r.Hint = L.T("Install it from Windows Settings > System > Optional features > View features (or Add a feature) > OpenSSH Client, then click the button again.");
                }
                return r;
            }
            r.Lines.Add(new[] { "ok", Os.IsUnix ? L.T("The SSH client is installed") : L.T("OpenSSH Client is installed") });

            string sshDir = SshDir;
            string key = Path.Combine(sshDir, KeyName);
            try
            {
                Directory.CreateDirectory(sshDir);
                string output;
                if (File.Exists(key))
                {
                    r.Lines.Add(new[] { "ok", L.F("SSH key: Framenal's key is already here ({0})", KeyName) });
                }
                else
                {
                    int code = RunQuiet(keygen, "-q -t ed25519 -N \"\" -C framenal -f " + QuoteArg(key), out output);
                    if (code != 0 || !File.Exists(key))
                    {
                        r.Lines.Add(new[] { "fail", L.F("Couldn't create an SSH key: {0}", output) });
                        return r;
                    }
                    r.Lines.Add(new[] { "ok", L.F("SSH key: created one for Framenal ({0})", KeyName) });
                }
                if (!File.Exists(key + ".pub"))
                {
                    if (RunQuiet(keygen, "-y -f " + QuoteArg(key), out output) != 0 || !output.StartsWith("ssh-"))
                    {
                        r.Lines[r.Lines.Count - 1] = new[] { "fail", L.F("Couldn't create an SSH key: {0}", output) };
                        return r;
                    }
                    File.WriteAllText(key + ".pub", output + "\n");
                }
            }
            catch (Exception ex)
            {
                r.Lines.Add(new[] { "fail", L.T("SSH key:") + " " + ex.Message });
                return r;
            }

            try
            {
                WriteSshConfig(Path.Combine(sshDir, "config"), hostName);
                r.Lines.Add(new[] { "ok", L.F("SSH shortcut: \"{0}\" points at {1}", Alias, "steamos@" + hostName) });
            }
            catch (Exception ex)
            {
                r.Lines.Add(new[] { "fail", L.F("Couldn't update the SSH settings: {0}", ex.Message) });
                return r;
            }
            // Setup just found this headset, so a different key from before means it was reset or replaced: trust the new one.
            string said, name;
            int port;
            if (!TestLogin(Alias, out said) && said.Contains(KeyChanged))
            {
                ResolveTarget(Alias, out name, out port);
                if (name != null && RunQuiet(keygen, "-R " + QuoteArg(name), out said) == 0)
                    r.Hint = L.F("{0} has a new SSH key (it was reset, or it's another Frame), so the old one is forgotten.", name);
            }
            r.Ok = true;
            return r;
        }

        // Replaces Framenal's block (or an older plain "Host frame" block) in ~/.ssh/config.
        public static void WriteSshConfig(string path, string hostName)
        {
            var kept = new List<string>();
            string existing = File.Exists(path) ? File.ReadAllText(path) : null;
            if (existing != null)
            {
                bool inOurs = false, inOldFrame = false, afterOurs = false;
                foreach (var line in existing.Replace("\r\n", "\n").Split('\n'))
                {
                    string t = line.Trim();
                    bool blankAfterOurs = afterOurs && t.Length == 0; // the block brings its own, so each rewrite doesn't add one
                    afterOurs = false;
                    if (blankAfterOurs) continue;
                    if (t == BlockStart) { inOurs = true; continue; }
                    if (inOurs) { if (t == BlockEnd) { inOurs = false; afterOurs = true; } continue; }
                    if (FrameHost.IsMatch(line)) { inOldFrame = true; continue; }
                    if (inOldFrame)
                    {
                        if (HostOrMatch.IsMatch(line)) inOldFrame = false;
                        else continue;
                    }
                    kept.Add(line);
                }
            }

            var block = new List<string>
            {
                BlockStart,
                "Host " + Alias,
                "    HostName " + hostName,
                "    User steamos",
                "    IdentityFile ~/.ssh/" + KeyName,
                "    IdentitiesOnly yes",
                "    StrictHostKeyChecking accept-new",
                "    ServerAliveInterval 30",
                BlockEnd,
                ""
            };
            // Go before the first Host/Match line, so options at the top of the file stay global.
            int at = kept.FindIndex(l => HostOrMatch.IsMatch(l));
            if (at < 0)
            {
                while (kept.Count > 0 && kept[kept.Count - 1].Trim().Length == 0) kept.RemoveAt(kept.Count - 1);
                if (kept.Count > 0) kept.Add("");
                at = kept.Count;
            }
            kept.InsertRange(at, block);
            string updated = string.Join("\n", kept).TrimEnd('\n') + "\n";
            if (existing != null)
            {
                if (existing.Replace("\r\n", "\n") == updated) return; // already up to date
                // Keep the first backup: it's the file as it was before Framenal touched it.
                string backup = path + ".bak-framenal";
                if (!File.Exists(backup)) File.Copy(path, backup);
            }
            File.WriteAllText(path, updated, new UTF8Encoding(false));
        }
    }
}
