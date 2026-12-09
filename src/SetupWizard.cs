// Framenal first-run setup: walks through connecting this PC to a Steam Frame over SSH.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Framenal
{
    class SetupWizard : Form
    {
        public const string Alias = "frame";
        const int TextW = 580;
        static readonly string[] StepNames = { "Welcome", "Developer Mode", "Find the headset", "Set up this PC", "Password-free login", "Done" };

        const string BlockStart = "# >>> Framenal >>>";
        const string BlockEnd = "# <<< Framenal <<<";
        // Markers and backup name used before the app was renamed from "Frame Terminal".
        const string OldBlockStart = "# >>> Frame Terminal >>>";
        const string OldBlockEnd = "# <<< Frame Terminal <<<";
        const string OldBackupSuffix = ".bak-frameterminal";
        static readonly Regex HostOrMatch = new Regex(@"^\s*(Host|Match)\s", RegexOptions.IgnoreCase);
        static readonly Regex FrameHost = new Regex(@"^\s*Host\s+frame\s*$", RegexOptions.IgnoreCase);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        readonly string appDir;
        int step, stepToken, searchSeq;
        bool devModeDone, found, pcReady, keyWorks;
        string hostName = "frame.local";

        BufferedPanel stepsPanel, nav;
        FlowLayoutPanel content;
        FlatButton backBtn, nextBtn, skipBtn;
        TextBox hostInputBox;
        Label findStatus1, findStatus2, findHint;

        // True when the user finished or chose to skip, so it shouldn't open by itself again.
        public bool MarkDone { get; private set; }

        public SetupWizard(string appDir)
        {
            this.appDir = appDir;
            Text = "Framenal setup";
            ClientSize = new Size(900, 580);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Ui;

            stepsPanel = new BufferedPanel { Dock = DockStyle.Left, Width = 220 };
            stepsPanel.Paint += StepsPanel_Paint;

            nav = new BufferedPanel { Dock = DockStyle.Bottom, Height = 64 };
            nav.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, nav.Width, 0);
            };
            skipBtn = new FlatButton("Skip setup", false);
            skipBtn.Click += delegate { MarkDone = true; DialogResult = DialogResult.Cancel; Close(); };
            backBtn = new FlatButton("Back", false);
            backBtn.Width = 100;
            backBtn.Click += delegate { if (step > 0) ShowStep(step - 1); };
            nextBtn = new FlatButton("NEXT", true);
            nextBtn.Width = 120;
            nextBtn.Click += delegate { Next(); };
            nav.Controls.Add(skipBtn);
            nav.Controls.Add(backBtn);
            nav.Controls.Add(nextBtn);
            nav.Resize += delegate { LayoutNav(); };

            content = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(32, 28, 20, 10)
            };

            // Last added is docked first: nav (bottom, full width), steps (left), content fills.
            Controls.Add(content);
            Controls.Add(stepsPanel);
            Controls.Add(nav);

            Shown += delegate { LayoutNav(); ShowStep(0); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int on = 1;
            try { if (DwmSetWindowAttribute(Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(Handle, 19, ref on, 4); } catch { }
        }

        // ---------- frame: step list and navigation ----------

        void LayoutNav()
        {
            int by = (nav.Height - 32) / 2;
            nextBtn.Location = new Point(nav.Width - 20 - nextBtn.Width, by);
            backBtn.Location = new Point(nextBtn.Left - 8 - backBtn.Width, by);
            skipBtn.Location = new Point(20, by);
        }

        void StepsPanel_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var p = new Pen(Theme.Line)) g.DrawLine(p, stepsPanel.Width - 1, 0, stepsPanel.Width - 1, stepsPanel.Height);
            TextRenderer.DrawText(g, "SETUP", Theme.Ui, new Rectangle(24, 0, 180, 52), Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            using (var p = new Pen(Theme.LineAccent)) g.DrawLine(p, 0, 51, stepsPanel.Width - 2, 51);
            for (int i = 0; i < StepNames.Length; i++)
            {
                int y = 74 + i * 44;
                bool done = i < step, current = i == step;
                var sq = new Rectangle(26, y + 7, 9, 9);
                if (done) { using (var b = new SolidBrush(Theme.Green)) g.FillRectangle(b, sq); }
                else if (current) { using (var b = new SolidBrush(Theme.Amber)) g.FillRectangle(b, sq); }
                else { using (var p = new Pen(Theme.Line)) g.DrawRectangle(p, sq); }
                TextRenderer.DrawText(g, StepNames[i], current ? Theme.UiBold : Theme.Ui, new Rectangle(46, y, 170, 24),
                    current ? Theme.Text : done ? Theme.Muted : Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }
        }

        void UpdateNav()
        {
            int last = StepNames.Length - 1;
            nextBtn.Text = step == 0 ? "START" : step == last ? "FINISH" : "NEXT";
            backBtn.Visible = step > 0 && step < last;
            skipBtn.Visible = step < last;
            nextBtn.Enabled = step == 0 || step == last ||
                (step == 1 && devModeDone) || (step == 2 && found) || (step == 3 && pcReady) || (step == 4 && keyWorks);
        }

        void Next()
        {
            if (step == StepNames.Length - 1)
            {
                MarkDone = true;
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            ShowStep(step + 1);
        }

        void ShowStep(int i)
        {
            step = i;
            stepToken++;
            content.SuspendLayout();
            while (content.Controls.Count > 0) content.Controls[0].Dispose();
            switch (i)
            {
                case 0: BuildWelcome(); break;
                case 1: BuildDevMode(); break;
                case 2: BuildFind(); break;
                case 3: BuildPc(); break;
                case 4: BuildKey(); break;
                default: BuildDone(); break;
            }
            content.ResumeLayout();
            content.AutoScrollPosition = new Point(0, 0);
            UpdateNav();
            stepsPanel.Invalidate();
        }

        // ---------- content helpers ----------

        void Heading(string text)
        {
            content.Controls.Add(new Label
            {
                Text = text,
                AutoSize = true,
                Font = new Font("Consolas", 14f, FontStyle.Bold),
                ForeColor = Theme.Text,
                Margin = new Padding(0, 0, 0, 16)
            });
        }

        Label Para(string text) { return Para(text, Theme.Text, 10); }

        Label Para(string text, Color color, int gapAfter)
        {
            var l = new Label
            {
                Text = text,
                AutoSize = true,
                MaximumSize = new Size(TextW, 0),
                ForeColor = color,
                Margin = new Padding(0, 0, 0, gapAfter)
            };
            content.Controls.Add(l);
            return l;
        }

        Label Status()
        {
            var l = new Label { AutoSize = true, MaximumSize = new Size(TextW, 0), Margin = new Padding(0, 3, 0, 3), Visible = false };
            content.Controls.Add(l);
            return l;
        }

        // Status lines read like Frametop's doctor.sh: "ok", "FAIL", "...".
        static void Set(Label l, string kind, string text)
        {
            string prefix = kind == "ok" ? "ok    " : kind == "fail" ? "FAIL  " : kind == "wait" ? "...   " : "";
            l.ForeColor = kind == "ok" ? Theme.Green : kind == "fail" ? Theme.Red : kind == "wait" ? Theme.Amber : Theme.Muted;
            l.Margin = kind == "info" ? new Padding(0, 10, 0, 3) : new Padding(0, 3, 0, 3);
            l.Text = prefix + text;
            l.Visible = true;
        }

        FlatButton AddButton(string text, bool primary)
        {
            var b = new FlatButton(text, primary);
            b.Margin = new Padding(0, 8, 0, 12);
            content.Controls.Add(b);
            return b;
        }

        // Runs work off the UI thread; the callback is dropped if the user has moved to another step.
        void Background<T>(Func<T> work, Action<T> done)
        {
            int token = stepToken;
            ThreadPool.QueueUserWorkItem(delegate
            {
                T result = default(T);
                try { result = work(); } catch { }
                try { BeginInvoke(new Action(delegate { if (!IsDisposed && token == stepToken) done(result); })); } catch { }
            });
        }

        // ---------- steps ----------

        void BuildWelcome()
        {
            Heading("Set up Framenal");
            Para("Framenal sends commands to your Steam Frame's Linux terminal over SSH, a secure remote login. " +
                 "This connects this PC to the headset. It takes a couple of minutes:", Theme.Text, 12);
            Para("  1. Turn on Developer Mode on the headset\n" +
                 "  2. Find the headset on your network\n" +
                 "  3. Set up SSH on this PC\n" +
                 "  4. Let this PC log in without typing a password", Theme.Muted, 20);
            var st = Status();
            Set(st, "wait", "Checking whether this PC can already reach the headset...");
            Background(() => { string d; return TestLogin(Alias, out d); }, ok =>
            {
                if (ok) Set(st, "ok", "Already connected: this PC can log in to the headset. You can skip setup, or go through it anyway.");
                else st.Visible = false;
            });
        }

        void BuildDevMode()
        {
            Heading("Turn on Developer Mode");
            Para("On the headset, do this once:", Theme.Text, 12);
            Para("1. Open Steam Settings > System.\n\n" +
                 "2. Turn on Developer Mode. This allows SSH, adb and remote desktop.\n\n" +
                 "3. In the list on the left, scroll down to Developer. Near the bottom of that page, choose Set User Password.\n\n" +
                 "4. Pick a password and remember it. You'll type it once in a later step, and the headset asks for it when a command uses sudo.",
                 Theme.Text, 14);
            var link = new LinkLabel
            {
                Text = "Valve's guide: Steam Frame developer setup",
                AutoSize = true,
                LinkColor = Theme.Amber,
                ActiveLinkColor = Theme.AmberHover,
                VisitedLinkColor = Theme.Amber,
                LinkBehavior = LinkBehavior.HoverUnderline,
                Margin = new Padding(0, 0, 0, 20)
            };
            link.LinkClicked += delegate
            {
                try { Process.Start("https://partner.steamgames.com/doc/steamhardware/steamframe/setup"); } catch { }
            };
            content.Controls.Add(link);

            var cb = new CheckBox
            {
                Text = "I've turned on Developer Mode and set a password",
                AutoSize = true,
                Font = Theme.UiBold,
                ForeColor = Theme.Text,
                FlatStyle = FlatStyle.Flat,
                Checked = devModeDone,
                Cursor = Cursors.Hand
            };
            cb.FlatAppearance.BorderColor = Theme.Amber;
            cb.FlatAppearance.CheckedBackColor = Theme.Amber;
            cb.CheckedChanged += delegate { devModeDone = cb.Checked; UpdateNav(); };
            content.Controls.Add(cb);
        }

        void BuildFind()
        {
            Heading("Find the headset");
            Para("Make sure the headset is on and connected to the same Wi-Fi network as this PC. " +
                 "Its network name is \"frame\" unless you changed it in Steam Settings > System > Hostname.", Theme.Text, 12);

            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 12) };
            var lbl = new Label { Text = "NAME OR IP", AutoSize = true, ForeColor = Theme.Muted, Font = Theme.UiBold, Margin = new Padding(0, 8, 10, 0) };
            hostInputBox = new TextBox { Text = hostName };
            var input = MainForm.MakeInput(hostInputBox, Theme.Ui);
            input.Size = new Size(230, 32);
            input.Margin = new Padding(0, 0, 8, 0);
            hostInputBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search(); }
            };
            var search = new FlatButton("Search", false);
            search.Margin = new Padding(0);
            search.Click += delegate { Search(); };
            row.Controls.Add(lbl);
            row.Controls.Add(input);
            row.Controls.Add(search);
            content.Controls.Add(row);

            findStatus1 = Status();
            findStatus2 = Status();
            findHint = Status();
            Search();
        }

        void Search()
        {
            string input = hostInputBox.Text.Trim();
            if (input.Length == 0) { input = "frame.local"; hostInputBox.Text = input; }
            found = false;
            UpdateNav();
            if (!MainForm.IsSafeHost(input) || input.Contains("@"))
            {
                searchSeq++;
                Set(findStatus1, "fail", "\"" + input + "\" doesn't look like a host name or IP address.");
                findStatus2.Visible = false;
                Set(findHint, "info", "Use the headset's name (like frame.local) or its IP address (like 192.168.1.50).");
                return;
            }
            var names = new List<string> { input };
            IPAddress tmp;
            if (!IPAddress.TryParse(input, out tmp) && !input.Contains(".")) names.Add(input + ".local");
            if (input.Equals("frame.local", StringComparison.OrdinalIgnoreCase)) names.Add("frame");

            found = false;
            UpdateNav();
            int seq = ++searchSeq;
            Set(findStatus1, "wait", "Looking for " + input + " ...");
            findStatus2.Visible = false;
            findHint.Visible = false;

            Background(() => FindHost(names), r =>
            {
                if (seq != searchSeq) return;
                if (r == null || r.Ip == null)
                {
                    Set(findStatus1, "fail", "Couldn't find \"" + input + "\" on the network.");
                    Set(findHint, "info", "Check the headset is on, awake, and on the same Wi-Fi as this PC, then click Search. " +
                        "If it still isn't found, type its IP address instead: it's in the headset's Wi-Fi settings, or your router's list of devices.");
                    return;
                }
                Set(findStatus1, "ok", "Found " + r.Name + " at " + r.Ip);
                if (!r.PortOpen)
                {
                    Set(findStatus2, "fail", "The headset isn't accepting SSH connections.");
                    Set(findHint, "info", "Check Developer Mode is turned on (previous step), then click Search again.");
                    return;
                }
                Set(findStatus2, "ok", "SSH is answering");
                hostName = r.Name;
                found = true;
                UpdateNav();
            });
        }

        class FindResult { public string Name; public string Ip; public bool PortOpen; }

        static FindResult FindHost(List<string> names)
        {
            var r = new FindResult();
            foreach (var n in names)
            {
                IPAddress ip;
                if (!IPAddress.TryParse(n, out ip))
                {
                    try
                    {
                        var addrs = Dns.GetHostAddresses(n);
                        ip = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.FirstOrDefault();
                    }
                    catch { ip = null; }
                }
                if (ip == null) continue;
                r.Name = n;
                r.Ip = ip.ToString();
                r.PortOpen = PortOpen(ip, 22, 3000);
                if (r.PortOpen) return r;
            }
            return r;
        }

        // True if the host name resolves and something answers on the port.
        internal static bool Reachable(string host, int port, int timeoutMs)
        {
            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip))
            {
                try
                {
                    var addrs = Dns.GetHostAddresses(host);
                    ip = addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.FirstOrDefault();
                }
                catch { return false; }
            }
            return ip != null && PortOpen(ip, port, timeoutMs);
        }

        static bool PortOpen(IPAddress ip, int port, int timeoutMs)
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

        void BuildPc()
        {
            Heading("Set up SSH on this PC");
            Para("This step:", Theme.Text, 6);
            Para("- checks that Windows' built-in SSH client (OpenSSH Client) is installed\n\n" +
                 "- creates an SSH key for this PC if it doesn't have one. The key is how the headset recognises this PC, " +
                 "so it doesn't ask for the password every time.\n\n" +
                 "- adds a shortcut called \"frame\" to your SSH settings (.ssh\\config in your user folder), pointing at steamos@" +
                 hostName + ". The old file is backed up first.", Theme.Muted, 14);
            var go = AddButton("SET UP THIS PC", true);
            var s1 = Status();
            var s2 = Status();
            var s3 = Status();
            var hint = Status();
            go.Click += delegate
            {
                go.Enabled = false;
                pcReady = false;
                UpdateNav();
                Set(s1, "wait", "Working...");
                s2.Visible = false;
                s3.Visible = false;
                hint.Visible = false;
                string host = hostName;
                Background(() => PreparePc(host), r =>
                {
                    go.Enabled = true;
                    if (r == null) { Set(s1, "fail", "Something went wrong. Try again."); return; }
                    var labels = new[] { s1, s2, s3 };
                    for (int k = 0; k < labels.Length; k++)
                    {
                        if (k < r.Lines.Count) Set(labels[k], r.Lines[k][0], r.Lines[k][1]);
                        else labels[k].Visible = false;
                    }
                    if (r.Hint != null) Set(hint, "info", r.Hint);
                    pcReady = r.Ok;
                    UpdateNav();
                });
            };
        }

        class PcResult
        {
            public List<string[]> Lines = new List<string[]>();
            public bool Ok;
            public string Hint;
        }

        static PcResult PreparePc(string hostName)
        {
            var r = new PcResult();
            string sys = Environment.SystemDirectory;
            string ssh = Path.Combine(sys, @"OpenSSH\ssh.exe");
            string keygen = Path.Combine(sys, @"OpenSSH\ssh-keygen.exe");
            if (!File.Exists(ssh) || !File.Exists(keygen))
            {
                r.Lines.Add(new[] { "fail", "OpenSSH Client isn't installed on this PC." });
                r.Hint = "Install it from Windows Settings > System > Optional features > View features (or Add a feature) > OpenSSH Client, then click the button again.";
                return r;
            }
            r.Lines.Add(new[] { "ok", "OpenSSH Client is installed" });

            string sshDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
            string key = Path.Combine(sshDir, "id_ed25519");
            try
            {
                Directory.CreateDirectory(sshDir);
                if (File.Exists(key) && File.Exists(key + ".pub"))
                {
                    r.Lines.Add(new[] { "ok", "SSH key: this PC already has one (id_ed25519)" });
                }
                else if (File.Exists(key))
                {
                    r.Lines.Add(new[] { "fail", "Found the key id_ed25519 but not its .pub file." });
                    r.Hint = "Recreate it in a terminal with:  ssh-keygen -y -f %USERPROFILE%\\.ssh\\id_ed25519 > %USERPROFILE%\\.ssh\\id_ed25519.pub";
                    return r;
                }
                else
                {
                    string output;
                    int code = RunQuiet(keygen, "-q -t ed25519 -N \"\" -C framenal -f " + MainForm.QuoteArg(key), out output);
                    if (code != 0 || !File.Exists(key + ".pub"))
                    {
                        r.Lines.Add(new[] { "fail", "Couldn't create an SSH key: " + output });
                        return r;
                    }
                    r.Lines.Add(new[] { "ok", "SSH key: created a new one for this PC" });
                }
            }
            catch (Exception ex)
            {
                r.Lines.Add(new[] { "fail", "SSH key: " + ex.Message });
                return r;
            }

            try
            {
                WriteSshConfig(Path.Combine(sshDir, "config"), hostName);
                r.Lines.Add(new[] { "ok", "SSH shortcut: \"" + Alias + "\" points at steamos@" + hostName });
            }
            catch (Exception ex)
            {
                r.Lines.Add(new[] { "fail", "Couldn't update the SSH settings: " + ex.Message });
                return r;
            }
            r.Ok = true;
            return r;
        }

        // Replaces Framenal's block (or an older plain "Host frame" block) in ~/.ssh/config.
        static void WriteSshConfig(string path, string hostName)
        {
            var kept = new List<string>();
            string existing = File.Exists(path) ? File.ReadAllText(path) : null;
            if (existing != null)
            {
                bool inOurs = false, inOldFrame = false;
                foreach (var line in existing.Replace("\r\n", "\n").Split('\n'))
                {
                    string t = line.Trim();
                    if (t == BlockStart || t == OldBlockStart) { inOurs = true; continue; }
                    if (inOurs) { if (t == BlockEnd || t == OldBlockEnd) inOurs = false; continue; }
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
                "    IdentityFile ~/.ssh/id_ed25519",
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
                if (!File.Exists(backup) && !File.Exists(path + OldBackupSuffix)) File.Copy(path, backup);
            }
            File.WriteAllText(path, updated, new UTF8Encoding(false));
        }

        void BuildKey()
        {
            Heading("Log in without a password");
            var st = Status();
            Set(st, "wait", "Checking whether this PC can already log in...");
            var info = Para("Click the button below. A small window opens and asks for the headset password you set earlier. " +
                            "Type it and press Enter. Nothing shows while you type; that's normal.\n\n" +
                            "The password goes straight to the headset: Framenal never sees or stores it. " +
                            "After this, the headset recognises this PC by its key.", Theme.Text, 6);
            info.Visible = false;
            var go = AddButton("COPY KEY TO HEADSET", true);
            go.Visible = false;
            var result = Status();
            var hint = Status();

            Background(() => { string d; return TestLogin(Alias, out d); }, ok =>
            {
                if (ok)
                {
                    Set(st, "ok", "Already done: this PC logs in to the headset without a password.");
                    keyWorks = true;
                    UpdateNav();
                }
                else
                {
                    st.Visible = false;
                    info.Visible = true;
                    go.Visible = true;
                }
            });

            go.Click += delegate
            {
                string script = Path.Combine(appDir, "setup-key.ps1");
                if (!File.Exists(script)) { Set(result, "fail", "setup-key.ps1 is missing from " + appDir); return; }
                Process p;
                try
                {
                    var psi = new ProcessStartInfo("powershell.exe",
                        "-NoProfile -ExecutionPolicy Bypass -File " + MainForm.QuoteArg(script) + " -HostName " + Alias);
                    psi.UseShellExecute = true;
                    p = Process.Start(psi);
                }
                catch (Exception ex) { Set(result, "fail", "Couldn't open the window: " + ex.Message); return; }

                go.Enabled = false;
                hint.Visible = false;
                Set(result, "wait", "Waiting for the key window. Type the password there; it closes when you press Enter at the end.");
                Background(() =>
                {
                    try { p.WaitForExit(); } catch { }
                    string detail;
                    bool ok = TestLogin(Alias, out detail);
                    return ok ? null : (detail ?? "");
                }, failure =>
                {
                    go.Enabled = true;
                    if (failure == null)
                    {
                        Set(result, "ok", "Done: this PC now logs in without a password.");
                        go.Visible = false;
                        keyWorks = true;
                        UpdateNav();
                    }
                    else
                    {
                        Set(result, "fail", "The headset still asks for a password.");
                        Set(hint, "info", "If the window said the password was wrong, check it on the headset (Developer > Set User Password) and click the button again." +
                            (failure.Length > 0 ? "\n\nssh said: " + failure : ""));
                    }
                });
            };
        }

        void BuildDone()
        {
            Heading("All set");
            Set(Status(), "ok", "Developer Mode is on");
            Set(Status(), "ok", "Found the headset: " + hostName);
            Set(Status(), "ok", "SSH is set up on this PC");
            Set(Status(), "ok", "This PC logs in without a password");
            content.Controls.Add(new Label { AutoSize = true, Height = 1, Margin = new Padding(0, 10, 0, 0) });
            Para("Using Framenal:", Theme.Text, 6);
            Para("- Type a command at the bottom and press Enter. The output appears in the big box.\n\n" +
                 "- Commands that need a real terminal (sudo, installers that ask questions, live programs like top) open in their own window by themselves. Ctrl+Enter forces a window; Ctrl+Shift+Enter forces running here.\n\n" +
                 "- If you're in another window when a long command finishes, Framenal flashes and pops up a notification. If the headset sleeps, it reconnects by itself.\n\n" +
                 "- Quick commands are on the right. Edit list adds your own.\n\n" +
                 "- Shell opens a full terminal on the headset.\n\n" +
                 "- Setup, in the top bar, runs this again.", Theme.Muted, 10);
        }

        // ---------- ssh helpers ----------

        internal static bool TestLogin(string host, out string detail)
        {
            detail = "";
            try
            {
                string output;
                int code = RunQuiet(MainForm.SshPath(),
                    "-T -o BatchMode=yes -o ConnectTimeout=6 -o StrictHostKeyChecking=accept-new " +
                    "-- " + MainForm.QuoteArg(host) + " " + MainForm.QuoteArg("echo frame-ok"), out output);
                bool ok = code == 0 && output.Contains("frame-ok");
                if (!ok)
                {
                    var lines = output.Trim().Split('\n');
                    detail = lines[lines.Length - 1].Trim();
                }
                return ok;
            }
            catch (Exception ex)
            {
                detail = ex.Message;
                return false;
            }
        }

        internal static int RunQuiet(string exe, string args, out string output)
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
    }
}
