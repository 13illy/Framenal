// Framenal first-run setup: walks through connecting this PC to a Steam Frame over SSH.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Framenal
{
    class SetupWizard : Form
    {
        const int TextW = 580;
        static readonly string[] StepNames = { "Welcome", "Developer Mode", "Find the headset", "Set up this PC", "Password-free login", "Done" };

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
            Text = L.T("Framenal setup");
            if (L.Rtl) { RightToLeft = RightToLeft.Yes; RightToLeftLayout = true; }
            ClientSize = new Size(900, 580);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Ui;
            Theme.DarkTitleBar(this);

            stepsPanel = new BufferedPanel { Dock = DockStyle.Left, Width = 220 };
            stepsPanel.Paint += StepsPanel_Paint;

            nav = new BufferedPanel { Dock = DockStyle.Bottom, Height = 64 };
            nav.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Theme.Line)) e.Graphics.DrawLine(p, 0, 0, nav.Width, 0);
            };
            skipBtn = new FlatButton(L.T("Skip setup"), false);
            skipBtn.Click += delegate { MarkDone = true; DialogResult = DialogResult.Cancel; Close(); };
            backBtn = new FlatButton(L.T("Back"), false);
            backBtn.Width = 100;
            backBtn.Click += delegate { if (step > 0) ShowStep(step - 1); };
            nextBtn = new FlatButton(L.T("NEXT"), true);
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
            TextRenderer.DrawText(g, L.T("SETUP"), Theme.Ui, new Rectangle(24, 0, 180, 52), Theme.Muted,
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
                TextRenderer.DrawText(g, L.T(StepNames[i]), current ? Theme.UiBold : Theme.Ui, new Rectangle(46, y, 170, 24),
                    current ? Theme.Text : done ? Theme.Muted : Theme.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            }
        }

        void UpdateNav()
        {
            int last = StepNames.Length - 1;
            nextBtn.Text = L.T(step == 0 ? "START" : step == last ? "FINISH" : "NEXT");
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

        // ---------- content helpers (they translate their text with L.T) ----------

        void Heading(string text)
        {
            content.Controls.Add(new Label
            {
                Text = L.T(text),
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
                Text = L.T(text),
                AutoSize = true,
                MaximumSize = new Size(TextW, 0),
                ForeColor = color,
                Margin = new Padding(0, 0, 0, gapAfter)
            };
            content.Controls.Add(l);
            return l;
        }

        // A list with a hanging indent, so wrapped lines line up with the text, not the number or dash.
        // Takes the same English block as Para (one translation key per list), translates it, then splits it
        // into items and draws the numbers or dashes itself.
        void List(bool numbered, string block, Color color, int gapAfter)
        {
            const int Indent = 26;
            var items = L.ListItems(L.T(block));
            for (int i = 0; i < items.Length; i++)
            {
                var row = new FlowLayoutPanel
                {
                    AutoSize = true,
                    WrapContents = false,
                    Margin = new Padding(0, 0, 0, i == items.Length - 1 ? gapAfter : 8)
                };
                row.Controls.Add(new Label
                {
                    Text = numbered ? (i + 1) + "." : "-",
                    AutoSize = false,
                    Size = new Size(Indent, 18),
                    ForeColor = numbered ? Theme.Amber : color,
                    Margin = new Padding(0)
                });
                row.Controls.Add(new Label
                {
                    Text = items[i],
                    AutoSize = true,
                    MaximumSize = new Size(TextW - Indent, 0),
                    ForeColor = color,
                    Margin = new Padding(0)
                });
                content.Controls.Add(row);
            }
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
            l.Text = prefix + L.T(text);
            l.Visible = true;
        }

        FlatButton AddButton(string text, bool primary)
        {
            var b = new FlatButton(L.T(text), primary);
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
            List(true, "  1. Turn on Developer Mode on the headset\n" +
                 "  2. Find the headset on your network\n" +
                 "  3. Set up SSH on this PC\n" +
                 "  4. Let this PC log in without typing a password", Theme.Muted, 20);
            var st = Status();
            Set(st, "wait", "Checking whether this PC can already reach the headset...");
            Background(() => { string d; return Ssh.TestLogin(Ssh.Alias, out d); }, ok =>
            {
                if (ok) Set(st, "ok", "Already connected: this PC can log in to the headset. You can skip setup, or go through it anyway.");
                else st.Visible = false;
            });
        }

        void BuildDevMode()
        {
            Heading("Turn on Developer Mode");
            Para("On the headset, do this once:", Theme.Text, 12);
            List(true, "1. Open Steam Settings > System.\n\n" +
                 "2. Turn on Developer Mode. This allows SSH, adb and remote desktop.\n\n" +
                 "3. In the list on the left, scroll down to Developer. Near the bottom of that page, choose Set User Password.\n\n" +
                 "4. Pick a password and remember it. You'll type it once in a later step, and the headset asks for it when a command uses sudo.",
                 Theme.Text, 14);
            var link = new LinkLabel
            {
                Text = L.T("Valve's guide: Steam Frame developer setup"),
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

            var cb = new AmberCheckBox(L.T("I've turned on Developer Mode and set a password")) { Checked = devModeDone };
            cb.CheckedChanged += delegate { devModeDone = cb.Checked; UpdateNav(); };
            content.Controls.Add(cb);
        }

        void BuildFind()
        {
            Heading("Find the headset");
            Para("Make sure the headset is on and connected to the same Wi-Fi network as this PC. " +
                 "Its network name is \"frame\" unless you changed it in Steam Settings > System > Hostname.", Theme.Text, 12);

            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 12) };
            var lbl = new Label { Text = L.T("NAME OR IP"), AutoSize = true, ForeColor = Theme.Muted, Font = Theme.UiBold, Margin = new Padding(0, 8, 10, 0) };
            hostInputBox = new TextBox { Text = hostName };
            var input = MainForm.MakeInput(hostInputBox, Theme.Ui);
            input.Size = new Size(230, 32);
            input.Margin = new Padding(0, 0, 8, 0);
            hostInputBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search(); }
            };
            var search = new FlatButton(L.T("Search"), false);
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
            if (!Ssh.IsSafeHost(input) || input.Contains("@"))
            {
                searchSeq++;
                Set(findStatus1, "fail", L.F("\"{0}\" doesn't look like a host name or IP address.", input));
                findStatus2.Visible = false;
                Set(findHint, "info", "Use the headset's name (like frame.local) or its IP address (like 192.168.1.50).");
                return;
            }
            var names = Ssh.SearchNames(input);

            found = false;
            UpdateNav();
            int seq = ++searchSeq;
            Set(findStatus1, "wait", L.F("Looking for {0} ...", input));
            findStatus2.Visible = false;
            findHint.Visible = false;

            foreach (var b in picks) b.Dispose();
            picks.Clear();
            bool everyFrame = input.Equals("frame.local", StringComparison.OrdinalIgnoreCase) || input.Equals("frame", StringComparison.OrdinalIgnoreCase);
            Background(() => everyFrame ? Ssh.FindFrames() : new List<FindResult>(), all =>
            {
                if (seq != searchSeq) return;
                if (all != null && all.Count > 1)
                {
                    // More than one Frame on this network: pick the one to set up.
                    Set(findStatus1, "ok", L.F("Found {0} headsets. Click the one to set up:", all.Count));
                    foreach (var f in all)
                    {
                        var r = f;
                        var b = new FlatButton(r.Name + "   " + r.Ip, false);
                        b.Margin = new Padding(0, 0, 0, 6);
                        b.Click += delegate
                        {
                            foreach (var other in picks) other.Primary = other == b;
                            foreach (var other in picks) other.Invalidate();
                            Set(findStatus2, "ok", L.F("Setting up {0} (SSH is answering)", r.Name));
                            hostName = r.Name;
                            found = true;
                            UpdateNav();
                        };
                        picks.Add(b);
                        content.Controls.Add(b);
                        content.Controls.SetChildIndex(b, content.Controls.GetChildIndex(findStatus1) + picks.Count);
                    }
                    return;
                }
                SearchOne(input, names, seq);
            });
        }

        readonly List<FlatButton> picks = new List<FlatButton>(); // the headsets to choose from, when the search finds several

        void SearchOne(string input, List<string> names, int seq)
        {
            Background(() => Ssh.FindHost(names), r =>
            {
                if (seq != searchSeq) return;
                if (r == null || r.Ip == null)
                {
                    Set(findStatus1, "fail", L.F("Couldn't find \"{0}\" on the network.", input));
                    Set(findHint, "info", "Check the headset is on, awake, and on the same Wi-Fi as this PC, then click Search. " +
                        "If it still isn't found, type its IP address instead: it's in the headset's Wi-Fi settings, or your router's list of devices.");
                    return;
                }
                Set(findStatus1, "ok", L.F("Found {0} at {1}", r.Name, r.Ip));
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

        void BuildPc()
        {
            Heading("Set up SSH on this PC");
            Para("This step:", Theme.Text, 6);
            List(false, L.F("- checks that Windows' built-in SSH client (OpenSSH Client) is installed\n\n" +
                 "- creates an SSH key for this PC if it doesn't have one. The key is how the headset recognises this PC, " +
                 "so it doesn't ask for the password every time.\n\n" +
                 "- adds a shortcut called \"frame\" to your SSH settings (.ssh\\config in your user folder), pointing at {0}. The old file is backed up first.", "steamos@" + hostName), Theme.Muted, 14);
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
                Background(() => Ssh.PreparePc(host), r =>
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

            Background(() => { string d; return Ssh.TestLogin(Ssh.Alias, out d); }, ok =>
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
                if (!File.Exists(script)) { Set(result, "fail", L.F("setup-key.ps1 is missing from {0}", appDir)); return; }
                Process p;
                try
                {
                    // Run as a command, not -File: a script policy set by Group Policy overrides -ExecutionPolicy Bypass and blocks files only.
                    Func<string, string> ps = s => "'" + s.Replace("'", "''") + "'";
                    var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -Command " + Ssh.QuoteArg(
                        "& ([scriptblock]::Create((Get-Content -Raw -LiteralPath " + ps(script) + "))) -HostName " + Ssh.Alias + " -Ssh " + ps(Ssh.SshPath())));
                    psi.UseShellExecute = true;
                    p = Process.Start(psi);
                }
                catch (Exception ex) { Set(result, "fail", L.F("Couldn't open the window: {0}", ex.Message)); return; }

                go.Enabled = false;
                hint.Visible = false;
                Set(result, "wait", "Waiting for the key window. Type the password there; it closes when you press Enter at the end.");
                Background(() =>
                {
                    try { p.WaitForExit(); } catch { }
                    string detail;
                    bool ok = Ssh.TestLogin(Ssh.Alias, out detail);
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
                        Set(hint, "info", L.T("If the window said the password was wrong, check it on the headset (Developer > Set User Password) and click the button again.") +
                            (failure.Length > 0 ? "\n\n" + L.F("ssh said: {0}", failure) : ""));
                    }
                });
            };
        }

        void BuildDone()
        {
            Heading("All set");
            Set(Status(), "ok", "Developer Mode is on");
            Set(Status(), "ok", L.F("Found the headset: {0}", hostName));
            Set(Status(), "ok", "SSH is set up on this PC");
            Set(Status(), "ok", "This PC logs in without a password");
            content.Controls.Add(new Label { AutoSize = true, Height = 1, Margin = new Padding(0, 10, 0, 0) });
            Para("Using Framenal:", Theme.Text, 6);
            List(false, "- Type a command at the bottom and press Enter. The output appears in the big box.\n\n" +
                 "- Commands that need a real terminal (sudo, installers that ask questions, live programs like top) open in their own window by themselves. Ctrl+Enter forces a window; Ctrl+Shift+Enter forces running here.\n\n" +
                 "- If you're in another window when a long command finishes, Framenal flashes and pops up a notification. If the headset sleeps, it reconnects by itself.\n\n" +
                 "- Quick commands are on the right. Edit list adds your own.\n\n" +
                 "- Shell opens a full terminal on the headset.\n\n" +
                 "- Setup, in the top bar, runs this again.", Theme.Muted, 10);
        }
        // The ssh work itself (finding the headset, keys, ~/.ssh/config, test login) is in Core.cs.
    }
}
