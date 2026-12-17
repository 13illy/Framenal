using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Framenal
{
    static class Check
    {
        static int Main(string[] args)
        {
            var dir = Path.Combine(Path.GetTempPath(), "framenal-android-check");
            Directory.CreateDirectory(dir);
            var remote = new Remote(dir);

            // The key line's shape. Whether a real server accepts it is the pairing check below.
            string pem = remote.PrivateKeyPem();
            var line = Remote.PublicKeyLine(pem).Split(' ');
            Assert(line[0] == "ssh-rsa" && line.Length == 3, "key line shape");

            var known = new Dictionary<string, string>();
            Assert(Remote.TrustHostKey(known, "h", "A"), "first key trusted");
            Assert(Remote.TrustHostKey(known, "h", "A"), "same key trusted");
            Assert(!Remote.TrustHostKey(known, "h", "B"), "changed key refused");

            Assert(Prompts.IsPassword("[sudo] password for steamos: "), "sudo prompt");
            Assert(Prompts.IsPassword("Enter passphrase for key '/x':"), "passphrase");
            Assert(!Prompts.IsPassword("steamos@frame:~$ echo password"), "not a prompt");
            Assert(string.Join(",", Prompts.Choices("Do you want to continue? [Y/n] ")) == "y,n", "Y/n");
            Assert(string.Join(",", Prompts.Choices("Are you sure you want to continue connecting (yes/no/[fingerprint])? ")) == "yes,no,fingerprint", "yes/no/fp");
            Assert(string.Join(",", Prompts.Choices("Proceed (y/N)?")) == "y,n", "y/N");
            Assert(Prompts.Choices("steamos@frame:~$ ls a/b").Count == 0, "path isn't a choice");
            Assert(Prompts.Choices("[sudo] password for steamos:").Count == 0, "no slash, no choice");
            Assert(!Prompts.IsPassword("Enter the mapping for spin:"), "spin: isn't a PIN");
            Assert(Prompts.IsShellPrompt("(1)(steamos@frame ~)$ ") && Prompts.IsShellPrompt("frame:~ # "), "shell prompts");
            Assert(!Prompts.IsShellPrompt("? Pick one (use arrow keys)"), "a menu isn't a prompt");

            // What the terminal's Clear and Copy last output rely on in XtermSharp: ESC[3J empties the scrollback, and a
            // line too long for the width is marked as wrapped onto the next.
            var xt = new XtermSharp.Terminal(new XtermSharp.SimpleTerminalDelegate(), new XtermSharp.TerminalOptions { Cols = 20, Rows = 5, Scrollback = 100 });
            var many = new StringBuilder();
            for (int i = 0; i < 30; i++) many.Append("line " + i + "\r\n");
            many.Append("$ " + new string('x', 25));
            var bytes = Encoding.UTF8.GetBytes(many.ToString());
            xt.Feed(bytes, bytes.Length);
            int last = xt.Buffer.YBase + xt.Buffer.Y;
            Assert(xt.Buffer.Lines.Length > 5 && xt.Buffer.Lines[last].IsWrapped && !xt.Buffer.Lines[last - 1].IsWrapped, "wrapped lines are marked");
            bytes = Encoding.UTF8.GetBytes("\x1b[H\x1b[2J\x1b[3J");
            xt.Feed(bytes, bytes.Length);
            Assert(xt.Buffer.YBase == 0 && xt.Buffer.Lines[0].TranslateToString(true, 0, -1).ToString().Trim() == "", "ESC[3J clears the scrollback: " + xt.Buffer.YBase);
            // Copy last output: what came after the line the command was typed on, the wrapped line joined again.
            bytes = Encoding.UTF8.GetBytes("$ ls\r\nold\r\n$ free -h\r\nMem: 15Gi\r\n" + new string('y', 30) + "\r\n$ ");
            xt.Feed(bytes, bytes.Length);
            string copied = Prompts.OutputAfter(xt, "$");
            Assert(copied == "Mem: 15Gi\n" + new string('y', 30) + "\n", "OutputAfter: " + copied);
            bytes = Encoding.UTF8.GetBytes("sleep 9\r\nstill going");
            xt.Feed(bytes, bytes.Length);
            Assert(Prompts.OutputAfter(xt, "$") == "still going\n" && Prompts.OutputAfter(xt, "#") == null, "OutputAfter while running, and no prompt");

            // A phone hotspot: the subnet sweep's addresses, and moving a paired headset's host key to its new address.
            var own = System.Net.IPAddress.Parse("192.168.43.1");
            var slash24 = Remote.SubnetHosts(own, 24);
            Assert(slash24.Count == 253 && !slash24.Contains("192.168.43.1") && slash24[0] == "192.168.43.2" && slash24[252] == "192.168.43.254", "a /24 is 254 addresses, ours left out");
            Assert(Remote.SubnetHosts(System.Net.IPAddress.Parse("10.4.7.9"), 16).Count == 253 && Remote.SubnetHosts(System.Net.IPAddress.Parse("10.4.7.9"), 16)[0] == "10.4.7.1", "wider than a /24 is capped to ours");
            Assert(Remote.SubnetHosts(System.Net.IPAddress.Parse("172.20.10.2"), 28).Count == 13, "a /28 hotspot (iPhone style)");
            Assert(Remote.SubnetHosts(own, 31).Count == 0 && Remote.SubnetHosts(System.Net.IPAddress.IPv6Loopback, 64).Count == 0, "no sweep of /31, /32 or IPv6");
            File.WriteAllLines(Path.Combine(dir, "known_hosts.txt"), new[] { "10.0.0.5 SHA256:aaa", "10.0.0.9 SHA256:bbb" });
            remote.MoveHost("10.0.0.5", "192.168.43.77");
            var moved = File.ReadAllLines(Path.Combine(dir, "known_hosts.txt"));
            Assert(moved.Length == 2 && Array.IndexOf(moved, "192.168.43.77 SHA256:aaa") >= 0 && Array.IndexOf(moved, "10.0.0.9 SHA256:bbb") >= 0, "MoveHost: " + string.Join(" | ", moved));
            remote.MoveHost("10.9.9.9", "10.0.0.1");
            Assert(File.ReadAllLines(Path.Combine(dir, "known_hosts.txt")).Length == 2, "MoveHost of an unknown host changes nothing");

            // The simulator build's fake Frames.
            var sim = new SimRemote(dir);
            File.Delete(Path.Combine(dir, "sim-paired.txt"));
            File.Delete(Path.Combine(dir, "known_hosts.txt"));
            var f2 = sim.Find(new List<string> { "frame-2.local", "frame-2" });
            Assert(f2.Ip == "10.0.0.22" && f2.PortOpen, "sim finds frame-2");
            Assert(!sim.Find(new List<string> { "frame-3.local" }).PortOpen, "sim frame-3 has Developer Mode off");
            Assert(Throws(() => sim.Connect("10.0.0.22")) is Renci.SshNet.Common.SshAuthenticationException, "sim unpaired");
            Assert(Throws(() => sim.InstallKey("10.0.0.22", "wrong")) != null, "sim wrong password");
            sim.InstallKey("10.0.0.22", "pw");
            sim.Connect("10.0.0.22");
            var simOut = new StringBuilder();
            bool simClosed = false;
            using (var sh = sim.OpenShell("10.0.0.22", 80, 24))
            {
                sh.Data += d => { lock (simOut) simOut.Append(Encoding.UTF8.GetString(d)); };
                sh.Closed += () => simClosed = true;
                Thread.Sleep(500);
                foreach (var t in new[] { "hostname\r", "sudo whoami\r", "secret\r", "count\r" }) { sh.Send(Encoding.UTF8.GetBytes(t)); Thread.Sleep(300); }
                Thread.Sleep(800);
                sh.Send(new byte[] { 3 });
                Thread.Sleep(300);
                sh.Send(Encoding.UTF8.GetBytes("drop\r"));
                Thread.Sleep(1000);
            }
            string so; lock (simOut) so = simOut.ToString();
            Assert(so.Contains("(steamos@frame-2 ~)$ hostname\r\nframe-2\r\n"), "sim hostname: " + so);
            Assert(so.Contains("[sudo] password for steamos: \r\nroot\r\n") && !so.Contains("secret"), "sim sudo hides the password: " + so);
            Assert(so.Contains("1\r\n") && so.Contains("^C\r\n(steamos@frame-2"), "sim count + Ctrl+C: " + so);
            Assert(simClosed && !sim.Reachable("10.0.0.22"), "sim drop");

            // The hotspot Frame: the name search misses it, the sweep finds it. An unpaired Frame is never "moved" to.
            Assert(sim.Find(new List<string> { "frame-hotspot", "frame-hotspot.local" }).Ip == null, "sim hotspot Frame hidden from the name search");
            Assert(sim.Sweep().Exists(r => r.Ip == "192.168.43.50" && r.Fingerprint == "SHA256:sim-frame-hotspot"), "sim sweep finds the hotspot Frame");
            Assert(sim.FindMoved("10.0.0.21") == null, "never paired: no move");

            // hop: paired frame-2 moves to the hotspot; FindMoved finds it by its host key, MoveHost follows it there.
            BringBackFrame2();
            simClosed = false;
            using (var sh = sim.OpenShell("10.0.0.22", 80, 24))
            {
                sh.Closed += () => simClosed = true;
                Thread.Sleep(500);
                sh.Send(Encoding.UTF8.GetBytes("hop\r"));
                Thread.Sleep(1000);
            }
            Assert(simClosed && !sim.Reachable("10.0.0.22"), "sim hop leaves the old address");
            string newIp = sim.FindMoved("10.0.0.22");
            Assert(newIp == "192.168.43.101", "FindMoved by host key: " + newIp);
            sim.MoveHost("10.0.0.22", newIp);
            sim.Connect(newIp); // same key at the new address: trusted, and still paired
            Assert(File.ReadAllText(Path.Combine(dir, "known_hosts.txt")).Contains("192.168.43.101 SHA256:sim-frame-2"), "known_hosts follows the move");

            // dotnet run -- sweep: the real sweep on this PC's own subnets, timed. Counts only, no addresses.
            if (args.Length == 1 && args[0] == "sweep")
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                int tried = remote.LocalSubnetHosts().Count;
                var swept = remote.Sweep();
                Console.WriteLine("Swept " + tried + " addresses in " + clock.ElapsedMilliseconds + " ms: " + swept.Count + " answer SSH, " +
                                  swept.FindAll(r => r.Fingerprint != null).Count + " with a host key.");
                Assert(clock.ElapsedMilliseconds < 5000 || tried > 254, "a /24 sweep takes under 5 s");
            }

            if (args.Length == 2)
            {
                remote.InstallKey(args[0], args[1]);
                remote.Connect(args[0]);
                var outText = new StringBuilder();
                int? code = remote.Run("echo hi; echo oops >&2; exit 3", (t, e) => outText.Append(e ? "E:" : "O:").Append(t), CancellationToken.None).Result;
                Assert(code == 3 && outText.ToString().Contains("O:hi") && outText.ToString().Contains("E:oops"), "run over ssh: " + code + " " + outText);
                var cts = new CancellationTokenSource(1000);
                Assert(remote.Run("sleep 30", (t, e) => { }, cts.Token).Result == null, "stop");

                // The terminal: a pty with the size we asked for, its output read through the xterm emulator.
                var term = new XtermSharp.Terminal(new XtermSharp.SimpleTerminalDelegate(), new XtermSharp.TerminalOptions { Cols = 50, Rows = 10 });
                using (var shell = remote.OpenShell(args[0], 50, 10))
                {
                    shell.Data += d => { lock (term) term.Feed(d, d.Length); };
                    shell.Send(Encoding.UTF8.GetBytes("echo T=$TERM C=$(tput cols)\n"));
                    string screen = "";
                    for (int i = 0; i < 50 && !screen.Contains("T=xterm-256color C=50"); i++)
                    {
                        Thread.Sleep(100);
                        lock (term) { var sb = new StringBuilder(); for (int r = 0; r < term.Buffer.Lines.Length; r++) sb.AppendLine(term.Buffer.Lines[r].TranslateToString(true, 0, -1).ToString()); screen = sb.ToString(); }
                    }
                    Assert(screen.Contains("T=xterm-256color C=50"), "terminal: " + screen);
                }
            }
            Console.WriteLine("All checks passed.");
            return 0;
        }

        // After the drop test, frame-2 is down for 15 s: bring it back now.
        static void BringBackFrame2() { SimRemote.Frames[1].DownUntil = DateTime.MinValue; }

        static Exception Throws(Action a) { try { a(); return null; } catch (Exception e) { return e; } }

        static void Assert(bool ok, string what)
        {
            if (!ok) { Console.WriteLine("FAILED: " + what); Environment.Exit(1); }
        }
    }
}
