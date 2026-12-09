// Framenal "smarts": spotting commands that need a real terminal, finished-command notifications,
// and reconnecting by itself when the headset comes back.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Framenal
{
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
                    return "sudo asks for your password";
                if (w0 == "su" || w0 == "passwd") return w0 + " asks for a password";
                if (FullScreen.Contains(w0)) return w0 + " needs a full terminal";
                if (prevSep == "|" && Shells.Contains(w0) && !words.Contains("-c"))
                    return "scripts piped into " + w0 + " often ask questions";
                if (w0 == "ssh" && words.Count <= 2) return "ssh opens an interactive login";
                if (w0 == "distrobox" && words.Count > 1 && words[1] == "enter" && !words.Contains("--"))
                    return "distrobox enter opens a shell";
                if (Repls.Contains(w0) && words.Count == 1) return w0 + " is interactive";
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

    partial class MainForm
    {
        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        static extern bool FlashWindowEx(ref FLASHWINFO info);

        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO
        {
            public uint cbSize;
            public IntPtr hwnd;
            public uint dwFlags;
            public uint uCount;
            public uint dwTimeout;
        }

        const int NotifyAfterSeconds = 10;
        const int WatchIntervalMs = 10000;

        NotifyIcon tray;
        System.Windows.Forms.Timer watchTimer;
        bool watching;
        bool? lastReachable;
        string resolvedFor, resolvedHost;
        int resolvedPort = 22;

        // ---------- notifications ----------

        void NotifyIfBackground(string command, int code, DateTime started)
        {
            if ((DateTime.Now - started).TotalSeconds < NotifyAfterSeconds) return;
            if (GetForegroundWindow() == Handle) return;

            var fi = new FLASHWINFO();
            fi.cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO));
            fi.hwnd = Handle;
            fi.dwFlags = 3 | 12; // flash caption + taskbar until the window comes to the front
            FlashWindowEx(ref fi);

            if (tray == null)
            {
                tray = new NotifyIcon();
                tray.Icon = Icon;
                tray.Text = "Framenal";
                tray.BalloonTipClicked += delegate { BringBack(); };
                tray.DoubleClick += delegate { BringBack(); };
            }
            tray.Visible = true;
            string shortCmd = command.Length > 120 ? command.Substring(0, 117) + "..." : command;
            tray.ShowBalloonTip(6000,
                code == 0 ? "Command finished" : "Command failed (exit " + code + ")",
                shortCmd, code == 0 ? ToolTipIcon.Info : ToolTipIcon.Warning);
        }

        void BringBack()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        // ---------- reconnecting by itself ----------

        void StartWatching()
        {
            watchTimer = new System.Windows.Forms.Timer();
            watchTimer.Interval = WatchIntervalMs;
            watchTimer.Tick += delegate { WatchTick(); };
            watchTimer.Start();
        }

        void StopWatching()
        {
            if (watchTimer != null) watchTimer.Stop();
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
        }

        void WatchTick()
        {
            if (watching) return;
            watching = true;
            string host = Host();
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool reachable = false;
                try
                {
                    if (resolvedFor != host) ResolveSshTarget(host);
                    reachable = resolvedHost != null && SetupWizard.Reachable(resolvedHost, resolvedPort, 2500);
                }
                catch { }
                try { BeginInvoke(new Action(delegate { watching = false; OnReachability(reachable); })); } catch { }
            });
        }

        // Asks ssh which real host name and port the shortcut (e.g. "frame") points at.
        void ResolveSshTarget(string host)
        {
            string output;
            string name = host, port = "22";
            resolvedFor = host;
            resolvedHost = null;
            if (!IsSafeHost(host)) return;
            if (SetupWizard.RunQuiet(SshPath(), "-G -- " + QuoteArg(host), out output) == 0)
            {
                foreach (var raw in output.Split('\n'))
                {
                    var line = raw.Trim();
                    if (line.StartsWith("hostname ")) name = line.Substring(9).Trim();
                    else if (line.StartsWith("port ")) port = line.Substring(5).Trim();
                }
            }
            int p;
            resolvedHost = name;
            resolvedPort = int.TryParse(port, out p) ? p : 22;
            resolvedFor = host;
        }

        void OnReachability(bool reachable)
        {
            bool? before = lastReachable;
            lastReachable = reachable;
            if (before == null || before == reachable) return;

            if (!reachable)
            {
                SetStatus("offline (asleep?)", Theme.Red);
                Append("\nLost the headset: it's asleep, off, or off the Wi-Fi. Framenal will reconnect when it's back.\n", Theme.Muted);
                return;
            }

            SetStatus("reconnecting...", Theme.Amber);
            string host = Host();
            ThreadPool.QueueUserWorkItem(delegate
            {
                string detail;
                bool ok = SetupWizard.TestLogin(host, out detail);
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        if (ok)
                        {
                            SetStatus("connected", Theme.Green);
                            Append("\nThe headset is back: reconnected.\n", Theme.Muted);
                        }
                        else if (detail != null && detail.Contains("Permission denied"))
                        {
                            SetStatus("needs key setup", Theme.Red);
                        }
                        else
                        {
                            SetStatus("can't connect", Theme.Red);
                        }
                    }));
                }
                catch { }
            });
        }
    }
}
