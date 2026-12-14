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

            // The simulator build's fake Frames.
            var sim = new SimRemote(dir);
            File.Delete(Path.Combine(dir, "sim-paired.txt"));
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

        static Exception Throws(Action a) { try { a(); return null; } catch (Exception e) { return e; } }

        static void Assert(bool ok, string what)
        {
            if (!ok) { Console.WriteLine("FAILED: " + what); Environment.Exit(1); }
        }
    }
}
