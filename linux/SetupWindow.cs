// Framenal for Linux: first-run setup, walking through connecting this computer to a Steam Frame over SSH.
// Mirrors src/SetupWizard.cs on Windows; the work itself is in src/Core.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Framenal
{
    class SetupWindow : Window
    {
        const double TextW = 580;
        static readonly string[] StepNames = { "Welcome", "Developer Mode", "Find the headset", "Set up this computer", "Password-free login", "Done" };

        int step, stepToken, searchSeq;
        bool devModeDone, found, pcReady, keyWorks;
        string hostName = "frame.local";
        volatile bool closed;

        StepList stepsPanel;
        StackPanel content;
        ScrollViewer contentScroll;
        FlatButton backBtn, nextBtn, skipBtn;
        TextBox hostInputBox;
        TextBlock findStatus1, findStatus2, findHint;

        // True when the user finished or chose to skip, so it shouldn't open by itself again.
        public bool MarkDone { get; private set; }
        // True when the user went all the way through (the "frame" shortcut is set up).
        public bool Finished { get; private set; }

        public SetupWindow()
        {
            Title = L.T("Framenal setup");
            Width = 900;
            Height = 580;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.B(Ui.Bg);
            FontFamily = Ui.Font;
            FontSize = Ui.UiSize;
            if (L.Rtl) FlowDirection = FlowDirection.RightToLeft;

            stepsPanel = new StepList { Width = 220 };

            skipBtn = new FlatButton(L.T("Skip setup"), false);
            skipBtn.Click += delegate { MarkDone = true; Close(); };
            backBtn = new FlatButton(L.T("Back"), false) { Width = 100 };
            backBtn.Click += delegate { if (step > 0) ShowStep(step - 1); };
            nextBtn = new FlatButton(L.T("NEXT"), true) { Width = 120 };
            nextBtn.Click += delegate { Next(); };

            var navGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(20, 0) };
            Grid.SetColumn(skipBtn, 0);
            Grid.SetColumn(backBtn, 2);
            Grid.SetColumn(nextBtn, 3);
            backBtn.Margin = new Thickness(0, 0, 8, 0);
            navGrid.Children.Add(skipBtn);
            navGrid.Children.Add(backBtn);
            navGrid.Children.Add(nextBtn);
            var nav = new DockPanel { Height = 64 };
            nav.Children.Add(Ui.Rule(Ui.Line, Dock.Top));
            nav.Children.Add(navGrid);
            DockPanel.SetDock(nav, Dock.Bottom);

            content = new StackPanel { Margin = new Thickness(32, 28, 20, 10) };
            contentScroll = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

            var left = new DockPanel();
            left.Children.Add(Ui.Rule(Ui.Line, Dock.Right));
            left.Children.Add(stepsPanel);
            DockPanel.SetDock(left, Dock.Left);

            var root = new DockPanel();
            root.Children.Add(nav);
            root.Children.Add(left);
            root.Children.Add(contentScroll);
            Content = root;

            Opened += delegate { ShowStep(0); };
            Closed += delegate { closed = true; stepToken++; };
        }

        // ---------- frame: step list and navigation ----------

        // The list of steps on the left, drawn by hand like the Windows app's.
        class StepList : Control
        {
            public int Step;

            // Drawn by hand, so it opts out of a right-to-left window's mirroring and mirrors its own layout (X).
            public StepList() { FlowDirection = FlowDirection.LeftToRight; }

            public override void Render(DrawingContext g)
            {
                var w = Bounds.Width;
                DrawText(g, L.T("SETUP"), false, Ui.Muted, 24, 26);
                g.FillRectangle(Ui.B(Ui.LineAccent), new Rect(0, 51, w, 1));
                for (int i = 0; i < StepNames.Length; i++)
                {
                    double y = 74 + i * 44;
                    bool done = i < Step, current = i == Step;
                    var sq = new Rect(X(26, 9), y + 7, 9, 9);
                    if (done) g.FillRectangle(Ui.B(Ui.Green), sq);
                    else if (current) g.FillRectangle(Ui.B(Ui.Amber), sq);
                    else g.DrawRectangle(new Pen(Ui.B(Ui.Line), 1), new Rect(X(26, 9) + 0.5, y + 7.5, 8, 8));
                    DrawText(g, L.T(StepNames[i]), current, current ? Ui.Text : done ? Ui.Muted : Ui.Dim, 46, y + 12);
                }
            }

            double X(double x, double width) { return L.Rtl ? Bounds.Width - x - width : x; }

            void DrawText(DrawingContext g, string text, bool bold, Color color, double x, double centerY)
            {
                var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    Ui.Face(bold), Ui.UiSize, Ui.B(color)) { MaxTextWidth = Math.Max(1, Bounds.Width - x - 8), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
                g.DrawText(ft, new Point(X(x, ft.Width), Math.Round(centerY - ft.Height / 2)));
            }
        }

        void UpdateNav()
        {
            int last = StepNames.Length - 1;
            nextBtn.Text = L.T(step == 0 ? "START" : step == last ? "FINISH" : "NEXT");
            backBtn.IsVisible = step > 0 && step < last;
            skipBtn.IsVisible = step < last;
            nextBtn.IsEnabled = step == 0 || step == last ||
                (step == 1 && devModeDone) || (step == 2 && found) || (step == 3 && pcReady) || (step == 4 && keyWorks);
        }

        void Next()
        {
            if (step == StepNames.Length - 1)
            {
                MarkDone = true;
                Finished = true;
                Close();
                return;
            }
            ShowStep(step + 1);
        }

        void ShowStep(int i)
        {
            step = i;
            stepToken++;
            content.Children.Clear();
            switch (i)
            {
                case 0: BuildWelcome(); break;
                case 1: BuildDevMode(); break;
                case 2: BuildFind(); break;
                case 3: BuildPc(); break;
                case 4: BuildKey(); break;
                default: BuildDone(); break;
            }
            contentScroll.Offset = new Vector(0, 0);
            UpdateNav();
            stepsPanel.Step = step;
            stepsPanel.InvalidateVisual();
        }

        // ---------- content helpers (they translate their text with L.T) ----------

        void Heading(string text)
        {
            var t = Ui.Label(L.T(text), Ui.Text, true, Ui.HeadingSize);
            t.Margin = new Thickness(0, 0, 0, 16);
            t.HorizontalAlignment = HorizontalAlignment.Left;
            content.Children.Add(t);
        }

        TextBlock Para(string text) { return Para(text, Ui.Text, 10); }

        TextBlock Para(string text, Color color, int gapAfter)
        {
            var l = new TextBlock
            {
                Text = L.T(text),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = TextW,
                HorizontalAlignment = HorizontalAlignment.Left,
                Foreground = Ui.B(color),
                Margin = new Thickness(0, 0, 0, gapAfter),
            };
            content.Children.Add(l);
            return l;
        }

        // A list with a hanging indent, so wrapped lines line up with the text, not the number or dash.
        // Takes the same English block as Para (one translation key per list), translates it, then splits it
        // into items and draws the numbers or dashes itself.
        void List(bool numbered, string block, Color color, int gapAfter)
        {
            const double Indent = 26;
            var items = L.ListItems(L.T(block));
            for (int i = 0; i < items.Length; i++)
            {
                var marker = new TextBlock
                {
                    Text = numbered ? (i + 1) + "." : "-",
                    Width = Indent,
                    Foreground = Ui.B(numbered ? Ui.Amber : color),
                };
                DockPanel.SetDock(marker, Dock.Left);
                var row = new DockPanel
                {
                    MaxWidth = TextW,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, i == items.Length - 1 ? gapAfter : 8),
                };
                row.Children.Add(marker);
                row.Children.Add(new TextBlock { Text = items[i], TextWrapping = TextWrapping.Wrap, Foreground = Ui.B(color) });
                content.Children.Add(row);
            }
        }

        TextBlock Status()
        {
            var l = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = TextW,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 3),
                IsVisible = false,
            };
            content.Children.Add(l);
            return l;
        }

        // Status lines read like Frametop's doctor.sh: "ok", "FAIL", "...".
        static void Set(TextBlock l, string kind, string text)
        {
            string prefix = kind == "ok" ? "ok    " : kind == "fail" ? "FAIL  " : kind == "wait" ? "...   " : "";
            var color = kind == "ok" ? Ui.Green : kind == "fail" ? Ui.Red : kind == "wait" ? Ui.Amber : Ui.Muted;
            l.Foreground = Ui.B(color);
            l.Margin = kind == "info" ? new Thickness(0, 10, 0, 3) : new Thickness(0, 3);
            l.Text = prefix + L.T(text);
            l.IsVisible = true;
        }

        FlatButton AddButton(string text, bool primary)
        {
            var b = new FlatButton(L.T(text), primary) { Margin = new Thickness(0, 8, 0, 12), HorizontalAlignment = HorizontalAlignment.Left };
            content.Children.Add(b);
            return b;
        }

        // Runs work off the UI thread; the callback is dropped if the user has moved to another step.
        void OffThread<T>(Func<T> work, Action<T> done)
        {
            int token = stepToken;
            Task.Run(delegate
            {
                T result = default(T);
                try { result = work(); } catch { }
                Dispatcher.UIThread.Post(delegate { if (token == stepToken) done(result); });
            });
        }

        // ---------- steps ----------

        void BuildWelcome()
        {
            Heading("Set up Framenal");
            Para("Framenal sends commands to your Steam Frame's Linux terminal over SSH, a secure remote login. " +
                 "This connects this computer to the headset. It takes a couple of minutes:", Ui.Text, 12);
            List(true, "  1. Turn on Developer Mode on the headset\n" +
                 "  2. Find the headset on your network\n" +
                 "  3. Set up SSH on this computer\n" +
                 "  4. Let this computer log in without typing a password", Ui.Muted, 20);
            var st = Status();
            Set(st, "wait", "Checking whether this computer can already reach the headset...");
            OffThread(() => { string d; return Ssh.TestLogin(Ssh.Alias, out d); }, ok =>
            {
                if (ok) Set(st, "ok", "Already connected: this computer can log in to the headset. You can skip setup, or go through it anyway.");
                else st.IsVisible = false;
            });
        }

        void BuildDevMode()
        {
            Heading("Turn on Developer Mode");
            Para("On the headset, do this once:", Ui.Text, 12);
            List(true, "1. Open Steam Settings > System.\n\n" +
                 "2. Turn on Developer Mode. This allows SSH, adb and remote desktop.\n\n" +
                 "3. In the list on the left, scroll down to Developer. Near the bottom of that page, choose Set User Password.\n\n" +
                 "4. Pick a password and remember it. You'll type it once in a later step, and the headset asks for it when a command uses sudo.",
                 Ui.Text, 14);
            var link = new TextBlock
            {
                Text = L.T("Valve's guide: Steam Frame developer setup"),
                Foreground = Ui.B(Ui.Amber),
                Cursor = new Cursor(StandardCursorType.Hand),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 20),
            };
            link.PointerEntered += delegate { link.TextDecorations = TextDecorations.Underline; };
            link.PointerExited += delegate { link.TextDecorations = null; };
            link.PointerReleased += delegate { Shell.Open("https://partner.steamgames.com/doc/steamhardware/steamframe/setup"); };
            content.Children.Add(link);

            var cb = new CheckBox
            {
                Content = L.T("I've turned on Developer Mode and set a password"),
                FontWeight = FontWeight.Bold,
                Foreground = Ui.B(Ui.Text),
                IsChecked = devModeDone,
                Cursor = new Cursor(StandardCursorType.Hand),
            };
            cb.IsCheckedChanged += delegate { devModeDone = cb.IsChecked == true; UpdateNav(); };
            content.Children.Add(cb);
        }

        void BuildFind()
        {
            Heading("Find the headset");
            Para("Make sure the headset is on and connected to the same Wi-Fi network as this computer. " +
                 "Its network name is \"frame\" unless you changed it in Steam Settings > System > Hostname.", Ui.Text, 12);

            var lbl = Ui.Label(L.T("NAME OR IP"), Ui.Muted, true);
            lbl.Margin = new Thickness(0, 0, 10, 0);
            hostInputBox = Ui.MakeInput(Ui.UiSize);
            hostInputBox.FlowDirection = FlowDirection.LeftToRight;
            hostInputBox.Text = hostName;
            hostInputBox.Width = 230;
            hostInputBox.Margin = new Thickness(0, 0, 8, 0);
            hostInputBox.AddHandler(KeyDownEvent, delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; Search(); }
            }, RoutingStrategies.Tunnel);
            var search = new FlatButton(L.T("Search"), false);
            search.Click += delegate { Search(); };
            content.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 12),
                Children = { lbl, hostInputBox, search },
            });

            findStatus1 = Status();
            findStatus2 = Status();
            findHint = Status();
            Search();
        }

        void Search()
        {
            string input = (hostInputBox.Text ?? "").Trim();
            if (input.Length == 0) { input = "frame.local"; hostInputBox.Text = input; }
            found = false;
            UpdateNav();
            if (!Ssh.IsSafeHost(input) || input.Contains("@"))
            {
                searchSeq++;
                Set(findStatus1, "fail", L.F("\"{0}\" doesn't look like a host name or IP address.", input));
                findStatus2.IsVisible = false;
                Set(findHint, "info", "Use the headset's name (like frame.local) or its IP address (like 192.168.1.50).");
                return;
            }
            var names = Ssh.SearchNames(input);
            int seq = ++searchSeq;
            Set(findStatus1, "wait", L.F("Looking for {0} ...", input));
            findStatus2.IsVisible = false;
            findHint.IsVisible = false;

            foreach (var b in picks) content.Children.Remove(b);
            picks.Clear();
            bool everyFrame = input.Equals("frame.local", StringComparison.OrdinalIgnoreCase) || input.Equals("frame", StringComparison.OrdinalIgnoreCase);
            OffThread(() => everyFrame ? Ssh.FindFrames() : new List<FindResult>(), all =>
            {
                if (seq != searchSeq) return;
                if (all != null && all.Count > 1)
                {
                    // More than one Frame on this network: pick the one to set up.
                    Set(findStatus1, "ok", L.F("Found {0} headsets. Click the one to set up:", all.Count));
                    int at = content.Children.IndexOf(findStatus1);
                    foreach (var f in all)
                    {
                        var r = f;
                        var b = new FlatButton(r.Name + "   " + r.Ip, false) { Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
                        b.Click += delegate
                        {
                            foreach (var other in picks) { other.Primary = other == b; other.InvalidateVisual(); }
                            Set(findStatus2, "ok", L.F("Setting up {0} (SSH is answering)", r.Name));
                            hostName = r.Name;
                            found = true;
                            UpdateNav();
                        };
                        picks.Add(b);
                        content.Children.Insert(at + picks.Count, b);
                    }
                    return;
                }
                SearchOne(input, names, seq);
            });
        }

        readonly List<FlatButton> picks = new List<FlatButton>(); // the headsets to choose from, when the search finds several

        void SearchOne(string input, List<string> names, int seq)
        {
            OffThread(() => Ssh.FindHost(names), r =>
            {
                if (seq != searchSeq) return;
                if (r == null || r.Ip == null)
                {
                    Set(findStatus1, "fail", L.F("Couldn't find \"{0}\" on the network.", input));
                    Set(findHint, "info", L.T("Check the headset is on, awake, and on the same Wi-Fi as this computer, then click Search. " +
                        "If it still isn't found, type its IP address instead: it's in the headset's Wi-Fi settings, or your router's list of devices.") +
                        "\n\n" + L.T("Names ending in .local need mDNS: on most desktops that's Avahi (the avahi-daemon and nss-mdns packages)."));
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
            Heading("Set up SSH on this computer");
            Para("This step:", Ui.Text, 6);
            List(false, L.F("- checks that the SSH client (OpenSSH) is installed\n\n" +
                 "- creates an SSH key for this computer if it doesn't have one. The key is how the headset recognises this computer, " +
                 "so it doesn't ask for the password every time.\n\n" +
                 "- adds a shortcut called \"frame\" to your SSH settings (~/.ssh/config), pointing at {0}. The old file is backed up first.", "steamos@" + hostName), Ui.Muted, 14);
            var go = AddButton("SET UP THIS COMPUTER", true);
            var s1 = Status();
            var s2 = Status();
            var s3 = Status();
            var hint = Status();
            go.Click += delegate
            {
                go.IsEnabled = false;
                pcReady = false;
                UpdateNav();
                Set(s1, "wait", "Working...");
                s2.IsVisible = false;
                s3.IsVisible = false;
                hint.IsVisible = false;
                string host = hostName;
                OffThread(() =>
                {
                    // ssh wants ~/.ssh private to this user.
                    var dir = Ssh.SshDir;
                    if (!Directory.Exists(dir))
                        Directory.CreateDirectory(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    return Ssh.PreparePc(host);
                }, r =>
                {
                    go.IsEnabled = true;
                    if (r == null) { Set(s1, "fail", "Something went wrong. Try again."); return; }
                    var labels = new[] { s1, s2, s3 };
                    for (int k = 0; k < labels.Length; k++)
                    {
                        if (k < r.Lines.Count) Set(labels[k], r.Lines[k][0], r.Lines[k][1]);
                        else labels[k].IsVisible = false;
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
            Set(st, "wait", "Checking whether this computer can already log in...");
            var info = Para("Click the button below. A terminal window opens and asks for the headset password you set earlier. " +
                            "Type it and press Enter. Nothing shows while you type; that's normal.\n\n" +
                            "The password goes straight to the headset: Framenal never sees or stores it. " +
                            "After this, the headset recognises this computer by its key.", Ui.Text, 6);
            info.IsVisible = false;
            var go = AddButton("COPY KEY TO HEADSET", true);
            go.IsVisible = false;
            var result = Status();
            var hint = Status();

            OffThread(() => { string d; return Ssh.TestLogin(Ssh.Alias, out d); }, ok =>
            {
                if (ok)
                {
                    Set(st, "ok", "Already done: this computer logs in to the headset without a password.");
                    keyWorks = true;
                    UpdateNav();
                }
                else
                {
                    st.IsVisible = false;
                    info.IsVisible = true;
                    go.IsVisible = true;
                }
            });

            go.Click += delegate
            {
                if (Os.FindOnPath("ssh-copy-id") == null)
                {
                    Set(result, "fail", "ssh-copy-id isn't installed.");
                    Set(hint, "info", "It comes with the SSH client: install openssh-client (Debian/Ubuntu), openssh-clients (Fedora) or openssh (Arch), then click the button again.");
                    return;
                }
                string marker;
                try
                {
                    marker = Path.Combine(AppInfo.CacheDir, "setup-key.result");
                    if (File.Exists(marker)) File.Delete(marker);
                }
                catch (Exception ex) { Set(result, "fail", L.F("Couldn't prepare the key window: {0}", ex.Message)); return; }

                var err = Terminal.Open(new List<string> { "bash", "-c", SetupKeyScript.Replace("\r", ""), "framenal", Ssh.Alias, marker });
                if (err != null) { Set(result, "fail", err); return; }

                go.IsEnabled = false;
                hint.IsVisible = false;
                Set(result, "wait", "Waiting for the key window. Type the password there; press Enter at the end to close it.");
                // Many terminals hand the window to a background server and return at once, so the script
                // leaves a marker file when it's done instead of us waiting for the process.
                OffThread(() =>
                {
                    var until = DateTime.Now.AddMinutes(15);
                    while (!File.Exists(marker) && DateTime.Now < until && !closed) System.Threading.Thread.Sleep(500);
                    if (!File.Exists(marker)) return "timeout";
                    string detail;
                    bool ok = Ssh.TestLogin(Ssh.Alias, out detail);
                    return ok ? null : (detail ?? "");
                }, failure =>
                {
                    go.IsEnabled = true;
                    if (failure == null)
                    {
                        Set(result, "ok", "Done: this computer now logs in without a password.");
                        go.IsVisible = false;
                        keyWorks = true;
                        UpdateNav();
                    }
                    else if (failure == "timeout")
                    {
                        Set(result, "fail", "The key window didn't finish.");
                        Set(hint, "info", "Click the button to try again.");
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

        // The Linux version of src/setup-key.ps1, run in a terminal window: copies this computer's SSH key to the
        // headset with ssh-copy-id, asking for the headset password once. $1 = host, $2 = marker file for the exit code.
        // It's built on Windows, so this string holds the source file's \r\n: the \r is stripped where it's run.
        const string SetupKeyScript = @"printf '\033]0;Framenal - copy key to headset\007'
finish() { printf '\n\033[%sm%s\033[0m\n\n' ""$1"" ""$2""; echo ""$3"" > ""$M""; read -r -p 'Press Enter to close this window' _; exit 0; }
M=""$2""
valid='^[]A-Za-z0-9_.@:%[][]A-Za-z0-9_.@:%[-]*$'  # the host must never look like an ssh option
[[ ""$1"" =~ $valid ]] || finish 31 ""'$1' isn't a valid headset name."" 1
printf '\n\033[33mConnecting to the headset (%s).\033[0m\n' ""$1""
echo ""Type the headset password when asked and press Enter. It won't show as you type.""
echo
ssh-copy-id -i ~/.ssh/framenal_ed25519.pub -o StrictHostKeyChecking=accept-new -- ""$1""
code=$?
[ $code -eq 0 ] && finish 32 'Done. This computer can now log in to the headset without a password.' 0
finish 31 ""That didn't work (exit code $code). Check the password and try again."" $code";

        void BuildDone()
        {
            Heading("All set");
            Set(Status(), "ok", "Developer Mode is on");
            Set(Status(), "ok", L.F("Found the headset: {0}", hostName));
            Set(Status(), "ok", "SSH is set up on this computer");
            Set(Status(), "ok", "This computer logs in without a password");
            content.Children.Add(new Border { Height = 10 });
            Para("Using Framenal:", Ui.Text, 6);
            List(false, "- Type a command at the bottom and press Enter. The output appears in the big box.\n\n" +
                 "- Commands that need a real terminal (sudo, installers that ask questions, live programs like top) open in their own window by themselves. Ctrl+Enter forces a window; Ctrl+Shift+Enter forces running here.\n\n" +
                 "- If you're in another window when a long command finishes, Framenal pops up a notification. If the headset sleeps, it reconnects by itself.\n\n" +
                 "- Quick commands are on the right. Edit list adds your own.\n\n" +
                 "- Shell opens a full terminal on the headset.\n\n" +
                 "- Setup, in the top bar, runs this again.", Ui.Muted, 10);
        }

    }
}
