// Framenal session logic shared by the Windows app and the Linux app: settings, command history, running a
// command over ssh and deciding what its exit code means, the reconnect check and the update-check decision.
// No UI references here, and C# 5 syntax only, so Windows' built-in compiler can build it too.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Framenal
{
    // settings.txt: host=, setup=done, updates=off, skip=<version>, language=<code> (none = system), hide-ips, hide-secrets. Windows writes CRLF, Linux LF.
    class Settings
    {
        public string Host = "frame";
        public bool SetupDone;
        public bool AutoUpdateCheck = true;  // updates=off turns the check on open off
        public string SkippedVersion = "";   // skip=<version> silences the prompt for that one version
        public string Language = "";         // language=<code> from L.Codes; "" follows the system
        public bool HideIps, HideSecrets;    // shown as blocks in the output (for screen recording); Copy gives the real text

        public static Settings Load(string path)
        {
            var s = new Settings();
            try
            {
                if (File.Exists(path))
                {
                    foreach (var line in File.ReadAllLines(path))
                    {
                        if (line.StartsWith("host=") && line.Length > 5) s.Host = line.Substring(5).Trim();
                        if (line.Trim() == "setup=done") s.SetupDone = true;
                        if (line.Trim() == "updates=off") s.AutoUpdateCheck = false;
                        if (line.StartsWith("skip=") && line.Length > 5) s.SkippedVersion = line.Substring(5).Trim();
                        if (line.StartsWith("language=")) s.Language = line.Substring(9).Trim();
                        if (line.Trim() == "hide-ips") s.HideIps = true;
                        if (line.Trim() == "hide-secrets") s.HideSecrets = true;
                    }
                }
            }
            catch { }
            return s;
        }

        public void Save(string path)
        {
            string nl = Environment.NewLine;
            try
            {
                File.WriteAllText(path, "host=" + Host + nl + (SetupDone ? "setup=done" + nl : "") +
                    (AutoUpdateCheck ? "" : "updates=off" + nl) + (SkippedVersion.Length > 0 ? "skip=" + SkippedVersion + nl : "") +
                    (Language.Length > 0 ? "language=" + Language + nl : "") +
                    (HideIps ? "hide-ips" + nl : "") + (HideSecrets ? "hide-secrets" + nl : ""));
            }
            catch { }
        }
    }

    // Hiding IP addresses and secrets in the output, for screen recording. Each hidden character becomes a block, so the
    // text keeps its length and a position in what's shown is the same position in the real text (Copy uses that).
    static class Privacy
    {
        // password=..., token ..., api_key=..., sshpass -p ..., curl -u user:..., scheme://user:...@ (the value only).
        static readonly Regex Secret = new Regex(
            @"\b(?:pass(?:word|wd)?|pwd|token|secret|api[_-]?key|bearer)\b\s*[=: ]\s*(?<v>[^\s'""]+)|\bsshpass\s+-p\s*(?<v>\S+)|" +
            @"\s-u\s*[^\s:]+:(?<v>\S+)|://[^/\s:@]+:(?<v>[^@\s]+)@", RegexOptions.IgnoreCase);
        // IPv4, and IPv6 written in full or with :: (not clock times like 08:30:53).
        static readonly Regex Ip = new Regex(
            @"(?<v>\b\d{1,3}(?:\.\d{1,3}){3}\b|\b(?:[0-9a-f]{1,4}:){7}[0-9a-f]{1,4}\b|\b[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*::(?:[0-9a-f]{1,4}(?::[0-9a-f]{1,4})*)?\b)",
            RegexOptions.IgnoreCase);
        public const char Block = '\u2588';

        public static string Mask(string text, bool ips, bool secrets)
        {
            if (string.IsNullOrEmpty(text) || !(ips || secrets)) return text;
            var c = text.ToCharArray();
            if (secrets) Hide(Secret, text, c);
            if (ips) Hide(Ip, text, c);
            return new string(c);
        }

        // The host box shows blocks while it holds an IP address and IPs are hidden.
        public static char HostChar(string text, bool hideIps)
        {
            return hideIps && Mask(text, true, false) != text ? Block : '\0';
        }

        static void Hide(Regex r, string text, char[] c)
        {
            foreach (Match m in r.Matches(text))
                foreach (Capture v in m.Groups["v"].Captures)
                    for (int i = v.Index; i < v.Index + v.Length; i++) if (c[i] != '\n') c[i] = Block;
        }
    }

    // headsets.txt: every Frame this computer has connected to, newest first: address, a tab, its hostname.
    class Headsets
    {
        public static List<string[]> Load(string path)
        {
            var list = new List<string[]>();
            try
            {
                if (File.Exists(path))
                    foreach (var line in File.ReadAllLines(path))
                    {
                        var p = line.Split('\t');
                        if (p[0].Trim().Length > 0) list.Add(new[] { p[0].Trim(), p.Length > 1 && p[1].Trim().Length > 0 ? p[1].Trim() : p[0].Trim() });
                    }
            }
            catch { }
            return list;
        }

        public static void Save(string path, List<string[]> list)
        {
            try { File.WriteAllLines(path, list.Select(h => h[0] + "\t" + h[1]).ToArray()); } catch { }
        }

        // Run on a background thread after a good connection check: finds the address and hostname of "host" and remembers them.
        public static void Learn(string path, string host)
        {
            string address, name = null, said;
            int port;
            Ssh.ResolveTarget(host, out address, out port);
            if (address == null) address = host;
            try { if (Ssh.RunQuiet(Ssh.SshPath(), Ssh.BatchArgs(host, "hostname", 6), out said) == 0 && said.Length > 0) name = said.Split('\n')[0].Trim(); }
            catch { }
            Remember(path, address, name);
        }

        public static void Remember(string path, string address, string name)
        {
            var list = Load(path);
            var old = list.FirstOrDefault(h => h[0] == address);
            list.RemoveAll(h => h[0] == address);
            // A name already given (by a rename, or an earlier hostname) stays; the hostname only fills in a missing one.
            bool named = old != null && old[1] != old[0];
            list.Insert(0, new[] { address, named ? old[1] : name ?? address });
            Save(path, list);
        }

        // Settings: gives a headset the name shown in the list ("" puts the address back, so the hostname can fill it in).
        public static void Rename(string path, string address, string name)
        {
            name = (name ?? "").Replace("\t", " ").Trim();
            var list = Load(path);
            foreach (var h in list) if (h[0] == address) h[1] = name.Length > 0 ? name : address;
            Save(path, list);
        }

        public static void Forget(string path, string address)
        {
            var list = Load(path);
            list.RemoveAll(h => h[0] == address);
            Save(path, list);
        }
    }

    // Up/Down in the command box.
    class CommandHistory
    {
        readonly List<string> items = new List<string>();
        int index;

        public bool Any { get { return items.Count > 0; } }

        public void Add(string cmd)
        {
            if (items.Count == 0 || items[items.Count - 1] != cmd) items.Add(cmd);
            index = items.Count;
        }

        public string Up()
        {
            index = Math.Max(0, index - 1);
            return items[index];
        }

        public string Down()
        {
            index = Math.Min(items.Count, index + 1);
            return index < items.Count ? items[index] : "";
        }
    }

    // Each window maps these to its colours, in this order.
    enum Tone { Text, Muted, Dim, Amber, Error, Red, Green }

    // What a finished command means: lines to print, the new status, and what to do next.
    class RunOutcome
    {
        public string Note;           // printed dim: "[exit N]" or the stopped line
        public string Status;         // new header status, or null to leave it
        public Tone StatusTone;
        public string Message;        // printed after the note, or null
        public Tone MessageTone;
        public bool? Reachable;       // what the reconnect watcher should now believe, or null to leave it
        public bool RerunInWindow;    // it needed a terminal: run it again in its own window
        public bool Notify;           // tell the user if they're in another window
    }

    // One command run on the headset with no terminal, output streamed line by line.
    class SshRun
    {
        public readonly string Command;
        public readonly DateTime Started = DateTime.Now;
        volatile bool needsTty, authFailed, keyChanged, stopRequested;
        Process p;

        public static string Intro1 { get { return L.T("Framenal - runs commands on your Steam Frame over SSH.\n"); } }
        public static string Intro2
        {
            get
            {
                return L.T("Type a command below and press Enter. Commands that need a real terminal (sudo, top,\n" +
                    "installers that ask questions) open in their own window by themselves.\n" +
                    "Ctrl+Enter always uses a window, Ctrl+Shift+Enter always runs here.\n");
            }
        }
        public const string TestCommand = "echo \"Connected to $(hostname) as $(whoami)\"";

        public SshRun(string command) { Command = command; }

        // The command for its own terminal window. The bell (\a) makes the window ask for attention when it ends.
        public static string ForWindow(string command)
        {
            return command + "; echo; printf '\\a'; read -n1 -s -r -p 'Done - press any key to close'";
        }

        public static string InvalidHost(string host)
        {
            return L.F("\"{0}\" isn't a valid headset name. Use \"frame\", a host name, or an IP address.\n", host);
        }

        // Starts ssh. line(text, isError) and exited(code) are called on background threads.
        public void Start(string host, Action<string, bool> line, Action<int> exited)
        {
            p = new Process();
            p.StartInfo = new ProcessStartInfo(Ssh.SshPath(), Ssh.BatchArgs(host, Command, 8))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true,
                RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                if (TtyDetect.OutputSaysNeedsTty(e.Data)) needsTty = true;
                line(Ssh.AnsiCodes.Replace(e.Data, "") + "\n", false);
            };
            p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
            {
                if (e.Data == null) return;
                if (e.Data.Contains("Permission denied")) authFailed = true;
                if (e.Data.Contains(Ssh.KeyChanged)) keyChanged = true;
                if (TtyDetect.OutputSaysNeedsTty(e.Data)) needsTty = true;
                line(Ssh.AnsiCodes.Replace(e.Data, "") + "\n", true);
            };
            p.Start();
            p.StandardInput.Close();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            var proc = p;
            var waiter = new System.Threading.Thread(delegate()
            {
                proc.WaitForExit();
                exited(proc.ExitCode);
            });
            waiter.IsBackground = true;
            waiter.Start();
        }

        // shortcut: commands run without a terminal (ssh -T), so the headset gets no hang-up signal when we disconnect; a real stop needs ssh -tt, which changes how output looks. Revisit if people rely on Stop.
        public void Stop()
        {
            stopRequested = true;
            Kill();
        }

        public void Kill()
        {
            try { if (p != null) p.Kill(); } catch { }
        }

        public RunOutcome Judge(int code)
        {
            var r = new RunOutcome();
            if (stopRequested)
            {
                r.Note = L.T("[stopped watching here. It may still be running on the headset; open Shell to check.]\n");
                return r;
            }
            r.Note = "[exit " + code + "]\n";
            r.StatusTone = Tone.Red;
            r.MessageTone = Tone.Error;
            if (code == 255 && keyChanged)
            {
                r.Status = "needs key setup";
                r.Message = L.T("The headset's SSH key changed: it was reset, or another Frame now has this name. Click Setup (top right) to trust it.\n");
            }
            else if (code == 255 && authFailed)
            {
                r.Status = "needs key setup";
                r.Message = L.T("The headset wants a password. Click Setup (top right) to set up password-free login.\n");
            }
            else if (code == 255)
            {
                r.Status = "can't connect";
                r.Message = L.T("Couldn't reach the headset. Check it's awake, on the same Wi-Fi, and Developer Mode is on.\n" +
                            "Framenal will reconnect by itself when the headset is back.\n");
                r.Reachable = false; // so the watcher announces it coming back
            }
            else
            {
                r.Status = "connected";
                r.StatusTone = Tone.Green;
                r.Reachable = true;
                // It failed because it wanted a terminal to ask questions in: run it again in a window.
                r.RerunInWindow = code != 0 && needsTty;
                if (r.RerunInWindow)
                {
                    r.Message = L.T("(It stopped because it needs a real terminal, so it's running again in its own window.)\n");
                    r.MessageTone = Tone.Muted;
                }
                r.Notify = !r.RerunInWindow;
            }
            return r;
        }

        // The title of the "finished while you were away" notification, or null if it was quick.
        public string NotifyTitle(int code)
        {
            if ((DateTime.Now - Started).TotalSeconds < 10) return null;
            return code == 0 ? L.T("Command finished") : L.F("Command failed (exit {0})", code);
        }

        public string ShortCommand
        {
            get { return Command.Length > 120 ? Command.Substring(0, 117) + "..." : Command; }
        }
    }

    // The reconnect watcher's check, run off the UI thread every 10 seconds.
    class ReachWatch
    {
        string resolvedFor, resolvedHost;
        int resolvedPort = 22;

        public static string Lost { get { return L.T("\nLost the headset: it's asleep, off, or off the Wi-Fi. Framenal will reconnect when it's back.\n"); } }
        public static string Back { get { return L.T("\nThe headset is back: reconnected.\n"); } }

        // Resolves the ssh target once per host, then checks something answers on its port.
        public bool Check(string host)
        {
            try
            {
                if (resolvedFor != host)
                {
                    string name; int port;
                    Ssh.ResolveTarget(host, out name, out port);
                    resolvedHost = name;
                    resolvedPort = port;
                    resolvedFor = host;
                }
                return resolvedHost != null && Ssh.Reachable(resolvedHost, resolvedPort, 2500);
            }
            catch { return false; }
        }

        // The status after trying to log in again: "connected", "needs key setup" or "can't connect".
        public static string LoginStatus(string host, out bool ok)
        {
            string detail;
            ok = Ssh.TestLogin(host, out detail);
            if (ok) return "connected";
            return detail != null && (detail.Contains("Permission denied") || detail.Contains(Ssh.KeyChanged)) ? "needs key setup" : "can't connect";
        }
    }

    // What an update check found, for the version link under the quick commands and the output pane.
    class UpdateCheck
    {
        public string LinkText;
        public ReleaseInfo Pending;   // newer release, or null
        public string Message;        // printed in the output pane, or null
        public Tone MessageTone;
        public string Tip;            // new tooltip for the link, or null to leave it
        public bool Offer;            // show the update dialog (if no other window is in the way, unless manual)

        public static string Idle { get { return "v" + AppVersion.Current + "  ·  " + L.T("check for updates"); } }
        public static string Checking { get { return "v" + AppVersion.Current + "  ·  " + L.T("checking..."); } }
        public static string IdleTip { get { return L.F("Framenal {0}. Click to check for a newer version.", AppVersion.Current); } }

        // manual: the user clicked, so report "up to date" and errors, and ignore a skipped version.
        public static UpdateCheck Decide(ReleaseInfo latest, Exception error, bool manual, string skippedVersion)
        {
            var r = new UpdateCheck();
            if (error != null || latest == null)
            {
                r.LinkText = Idle;
                if (manual)
                {
                    r.Message = "\n" + L.F("Couldn't check for updates: {0}", error != null ? error.Message : L.T("no reply")) +
                                "\n" + L.F("You can also look at {0}", Updater.ReleasesPage) + "\n";
                    r.MessageTone = Tone.Error;
                }
                return r;
            }
            if (!Updater.IsNewer(latest.Version))
            {
                r.LinkText = "v" + AppVersion.Current + "  ·  " + L.T("up to date");
                if (manual) r.Message = L.F("\nFramenal {0} is the latest version.\n", AppVersion.Current);
                r.MessageTone = Tone.Muted;
                return r;
            }
            r.Pending = latest;
            r.LinkText = L.F("Update to {0} available", latest.Version);
            r.Tip = L.F("Framenal {0} is out (you have {1}). Click to see what's new.", latest.Version, AppVersion.Current);
            bool skipped = !manual && string.Equals(skippedVersion, latest.Version, StringComparison.OrdinalIgnoreCase);
            if (skipped) return r;
            r.Message = L.F("\nFramenal {0} is available (you have {1}).\n", latest.Version, AppVersion.Current);
            r.MessageTone = Tone.Amber;
            r.Offer = true;
            return r;
        }
    }
}
