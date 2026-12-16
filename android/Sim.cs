// The simulator build (dotnet publish -p:FramenalSim=true): "Framenal SIM", its own app next to the real one, with fake
// Steam Frames instead of the network, for testing setup, the headset picker and the terminal without a headset.
//   frame         10.0.0.21   found by the search
//   frame-2       10.0.0.22   found by the search (a second Frame on the same Wi-Fi)
//   frame-3       10.0.0.23   Developer Mode off: found, but SSH doesn't answer
//   frame-office  10.0.0.30   only by its name or IP
//   frame-hotspot 192.168.43.50  on the phone's hotspot: its name never resolves, only the subnet sweep finds it
// Any password pairs except "wrong". In the shell, type help for the test commands (hop moves a Frame to the hotspot).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Renci.SshNet.Common;

namespace Framenal
{
    class SimFrame
    {
        public string Name, Ip;
        public bool DevMode = true;
        public bool Hidden;        // on the phone's hotspot: found by its IP or the sweep, never by its name
        public DateTime DownUntil; // after the shell's drop command
        public bool Up { get { return DevMode && DateTime.Now >= DownUntil; } }
        public string Key { get { return "SHA256:sim-" + Name; } } // its host key: the same wherever it moves
    }

    class SimRemote : Remote
    {
        public static readonly SimFrame[] Frames =
        {
            new SimFrame { Name = "frame", Ip = "10.0.0.21" },
            new SimFrame { Name = "frame-2", Ip = "10.0.0.22" },
            new SimFrame { Name = "frame-3", Ip = "10.0.0.23", DevMode = false },
            new SimFrame { Name = "frame-office", Ip = "10.0.0.30" },
            new SimFrame { Name = "frame-hotspot", Ip = "192.168.43.50", Hidden = true },
        };
        static readonly Random random = new Random();
        readonly string pairedPath;
        SimFrame connected;

        public SimRemote(string dir) : base(dir) { pairedPath = Path.Combine(dir, "sim-paired.txt"); }

        public static SimFrame Lookup(string host)
        {
            string n = host.EndsWith(".local") ? host.Substring(0, host.Length - 6) : host;
            return Frames.FirstOrDefault(f => (f.Name == n && !f.Hidden) || f.Ip == n);
        }

        static void Wait(int min, int max) { int ms; lock (random) ms = random.Next(min, max); Thread.Sleep(ms); }

        // Paired by the Frame itself (its key on the headset), so a Frame that moves to a new IP stays paired.
        bool Paired(SimFrame f) { return File.Exists(pairedPath) && File.ReadAllLines(pairedPath).Contains(f.Name); }

        SimFrame Reach(string host)
        {
            Wait(200, 700);
            var f = Lookup(host);
            if (f == null) throw new InvalidOperationException("No such host is known: " + host);
            if (!f.Up) throw new System.Net.Sockets.SocketException(10061); // connection refused
            return f;
        }

        public override void Connect(string host)
        {
            var f = Reach(host);
            var known = LoadKnown(); // like the real one: trust the host key the first time, then refuse a different one
            if (!TrustHostKey(known, host, f.Key)) throw new InvalidOperationException("The headset's identity changed since last time.");
            SaveKnown(known);
            if (!Paired(f)) throw new SshAuthenticationException("Permission denied (publickey).");
            connected = f;
        }

        public override void InstallKey(string host, string password)
        {
            var f = Reach(host);
            Wait(300, 900);
            if (password == "wrong") throw new SshAuthenticationException("Permission denied (password).");
            File.AppendAllLines(pairedPath, new[] { f.Name });
        }

        public override async Task<int?> Run(string command, Action<string, bool> line, CancellationToken stop)
        {
            await Task.Delay(150);
            var f = connected;
            if (f == null || !f.Up) throw new SshConnectionException("Client not connected.");
            if (command == "hostname") line(f.Name + "\n", false);
            else if (command.Contains(".bash_history")) foreach (var l in new[] { "uname -r", "ls", "sudo steamos-update check" }) line(l + "\n", false);
            else line("(simulated) " + command + "\n", false);
            return 0;
        }

        public override IShell OpenShell(string host, int cols, int rows)
        {
            Connect(host);
            return new SimShell(connected);
        }

        public override FindResult Find(List<string> names)
        {
            foreach (var n in names)
            {
                var f = Lookup(n);
                if (f == null) continue;
                Wait(150, 900);
                return new FindResult { Name = n, Ip = f.Ip, PortOpen = f.Up };
            }
            System.Net.IPAddress ip;
            if (names.Count > 0 && System.Net.IPAddress.TryParse(names[0], out ip)) { Wait(1500, 2500); return new FindResult { Name = names[0], Ip = names[0] }; }
            Thread.Sleep(2500); // a name nobody has waits out its lookup, like the real search
            return new FindResult();
        }

        public override bool Reachable(string host) { Wait(100, 300); var f = Lookup(host); return f != null && f.Up; }

        // The sweep: every fake Frame answering SSH, by IP only, like the real one.
        public override List<string> LocalSubnetHosts() { return Frames.Select(f => f.Ip).ToList(); }
        public override string HostKeyFingerprint(string ip) { var f = Lookup(ip); return f != null && f.Up ? f.Key : null; }
        public override List<SweepResult> Sweep()
        {
            Wait(1500, 3000);
            return Frames.Where(f => f.Up).Select(f => new SweepResult { Name = f.Ip, Ip = f.Ip, PortOpen = true, Fingerprint = f.Key }).ToList();
        }

        public override void Disconnect() { connected = null; }
    }

    // A small pretend bash: echoes typing, runs a handful of test commands, handles Ctrl+C, Ctrl+D and a sudo password.
    class SimShell : IShell
    {
        public event Action<byte[]> Data;
        public event Action Closed;
        readonly SimFrame frame;
        readonly StringBuilder line = new StringBuilder();
        readonly object gate = new object();
        bool echo = true, closed, escape, root;
        string sudoWaiting; // the command sudo runs once the password is typed
        CancellationTokenSource running;

        public SimShell(SimFrame f)
        {
            frame = f;
            Task.Delay(300).ContinueWith(delegate
            {
                Out("Simulated Steam Frame \"" + f.Name + "\" (Framenal SIM). Type help for the test commands.\r\n");
                Prompt();
            });
        }

        void Out(string s)
        {
            lock (gate)
            {
                if (closed) return;
                var d = Data;
                if (d != null) d(Encoding.UTF8.GetBytes(s));
            }
        }

        void Prompt() { Out("(" + (root ? "root" : "steamos") + "@" + frame.Name + " ~)" + (root ? "# " : "$ ")); }

        public void Resize(int cols, int rows) { }

        public void Send(byte[] bytes)
        {
            foreach (char c in Encoding.UTF8.GetString(bytes))
            {
                if (running != null) { if (c == '\x03') running.Cancel(); continue; }
                if (escape) { if (char.IsLetter(c) || c == '~') escape = false; continue; } // arrows and the like: ignored
                if (c == '\x1b') escape = true;
                else if (c == '\x03') { Out("^C\r\n"); line.Clear(); echo = true; sudoWaiting = null; Prompt(); }
                else if (c == '\x04' && line.Length == 0) { Out("logout\r\n"); End(); return; }
                else if (c == '\r' || c == '\n') { Out("\r\n"); string l = line.ToString(); line.Clear(); Handle(l); }
                else if (c == '\x7f' || c == '\b') { if (line.Length > 0) { line.Length--; if (echo) Out("\b \b"); } }
                else if (c >= ' ') { line.Append(c); if (echo) Out(c.ToString()); }
            }
        }

        void Handle(string l)
        {
            if (sudoWaiting != null)
            {
                echo = true;
                if (l == "wrong") { Out("Sorry, try again.\r\n[sudo] password for steamos: "); echo = false; return; }
                string cmd = sudoWaiting;
                sudoWaiting = null;
                bool was = root;
                root = true;
                Run(cmd, delegate { root = was; });
                return;
            }
            l = l.Trim();
            if (l.StartsWith("sudo "))
            {
                sudoWaiting = l.Substring(5).Trim();
                Out("[sudo] password for steamos: ");
                echo = false; // like the real one: nothing shows while you type the password
                return;
            }
            Run(l, null);
        }

        void Run(string l, Action after)
        {
            string cmd = l.Split(' ')[0], args = l.Length > cmd.Length ? l.Substring(cmd.Length + 1) : "";
            Action done = delegate { if (after != null) after(); Prompt(); };
            switch (cmd)
            {
                case "": break;
                case "help":
                    Out("Test commands:\r\n" +
                        "  hostname, whoami, ls, pwd, uptime, uname -a, date, echo TEXT, clear\r\n" +
                        "  sudo CMD       asks for a password (any; \"wrong\" fails)\r\n" +
                        "  count          a line every half second until Stop (Ctrl+C)\r\n" +
                        "  sleep N        waits N seconds\r\n" +
                        "  colors         16, 256 and 24-bit colour\r\n" +
                        "  flood          2000 lines at once\r\n" +
                        "  drop           the headset vanishes for 15 s (tests reconnecting)\r\n" +
                        "  hop            the headset moves to the phone's hotspot, at a new IP (tests finding it again)\r\n" +
                        "  exit           ends the shell\r\n");
                    break;
                case "hostname": Out(frame.Name + "\r\n"); break;
                case "whoami": Out((root ? "root" : "steamos") + "\r\n"); break;
                case "ls": Out("\x1b[1;34mDesktop\x1b[0m  \x1b[1;34mDownloads\x1b[0m  notes.txt  \x1b[1;32mtest.sh\x1b[0m\r\n"); break;
                case "pwd": Out("/home/steamos\r\n"); break;
                case "uptime": Out(" " + DateTime.Now.ToString("HH:mm:ss") + " up 2:14,  1 user,  load average: 0.31, 0.27, 0.22\r\n"); break;
                case "uname": Out("Linux " + frame.Name + " 6.11.11-valve-sim #1 SMP PREEMPT_DYNAMIC aarch64 GNU/Linux\r\n"); break;
                case "date": Out(DateTime.Now.ToString("ddd MMM d HH:mm:ss yyyy") + "\r\n"); break;
                case "echo": Out(args + "\r\n"); break;
                case "clear": Out("\x1b[H\x1b[2J"); break;
                case "exit": case "logout": Out("logout\r\n"); End(); return;
                case "colors":
                    var sb = new StringBuilder();
                    for (int i = 0; i < 16; i++) sb.Append("\x1b[48;5;" + i + "m  ");
                    sb.Append("\x1b[0m\r\n");
                    for (int i = 16; i < 232; i += 6) sb.Append("\x1b[48;5;" + i + "m ");
                    sb.Append("\x1b[0m\r\n");
                    for (int i = 0; i < 32; i++) sb.Append("\x1b[48;2;" + (i * 8) + ";80;" + (255 - i * 8) + "m ");
                    sb.Append("\x1b[0m  (24-bit)\r\n\x1b[1mbold\x1b[0m \x1b[4munderline\x1b[0m \x1b[31mred\x1b[0m \x1b[33mamber\x1b[0m\r\n");
                    Out(sb.ToString());
                    break;
                case "flood":
                    var all = new StringBuilder();
                    for (int i = 1; i <= 2000; i++) all.Append("line " + i + " of 2000: the quick brown fox jumps over the lazy dog\r\n");
                    Out(all.ToString());
                    break;
                case "count": case "sleep":
                    int seconds;
                    bool counting = cmd == "count";
                    if (!counting && !int.TryParse(args, out seconds)) { Out("sleep: missing operand\r\n"); break; }
                    int.TryParse(args, out seconds);
                    var stop = running = new CancellationTokenSource();
                    Task.Run(async delegate
                    {
                        try
                        {
                            for (int n = 1; counting || n <= seconds * 2; n++)
                            {
                                await Task.Delay(500, stop.Token);
                                if (counting) Out(n + "\r\n");
                            }
                        }
                        catch (OperationCanceledException) { Out("^C\r\n"); }
                        running = null;
                        done();
                    });
                    return;
                case "drop":
                    Out("(simulator) " + frame.Name + " drops off the Wi-Fi for 15 seconds...\r\n");
                    frame.DownUntil = DateTime.Now.AddSeconds(15);
                    Task.Delay(500).ContinueWith(delegate { End(); });
                    return;
                case "hop":
                    Out("(simulator) " + frame.Name + " joins the phone's hotspot and gets a new address...\r\n");
                    frame.Ip = "192.168.43." + (100 + Array.IndexOf(SimRemote.Frames, frame));
                    Task.Delay(500).ContinueWith(delegate { End(); });
                    return;
                default: Out("bash: " + cmd + ": command not found\r\n"); break;
            }
            done();
        }

        void End()
        {
            lock (gate) { if (closed) return; closed = true; }
            if (running != null) running.Cancel();
            var c = Closed;
            if (c != null) Task.Run(c);
        }

        public void Dispose() { lock (gate) closed = true; if (running != null) running.Cancel(); }
    }
}
