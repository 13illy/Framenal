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
            Title = "Framenal setup";
            Width = 900;
            Height = 580;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Ui.B(Ui.Bg);
            FontFamily = Ui.Font;
            FontSize = Ui.UiSize;

            stepsPanel = new StepList { Width = 220 };

            skipBtn = new FlatButton("Skip setup", false);
            skipBtn.Click += delegate { MarkDone = true; Close(); };
            backBtn = new FlatButton("Back", false) { Width = 100 };
            backBtn.Click += delegate { if (step > 0) ShowStep(step - 1); };
            nextBtn = new FlatButton("NEXT", true) { Width = 120 };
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

            public override void Render(DrawingContext g)
            {
                var w = Bounds.Width;
                DrawText(g, "SETUP", false, Ui.Muted, 24, 26);
                g.FillRectangle(Ui.B(Ui.LineAccent), new Rect(0, 51, w, 1));
                for (int i = 0; i < StepNames.Length; i++)
                {
                    double y = 74 + i * 44;
                    bool done = i < Step, current = i == Step;
                    var sq = new Rect(26, y + 7, 9, 9);
                    if (done) g.FillRectangle(Ui.B(Ui.Green), sq);
                    else if (current) g.FillRectangle(Ui.B(Ui.Amber), sq);
                    else g.DrawRectangle(new Pen(Ui.B(Ui.Line), 1), new Rect(26.5, y + 7.5, 8, 8));
                    DrawText(g, StepNames[i], current, current ? Ui.Text : done ? Ui.Muted : Ui.Dim, 46, y + 12);
                }
            }

            static void DrawText(DrawingContext g, string text, bool bold, Color color, double x, double centerY)
            {
                var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    Ui.Face(bold), Ui.UiSize, Ui.B(color));
                g.DrawText(ft, new Point(x, Math.Round(centerY - ft.Height / 2)));
            }
        }

        void UpdateNav()
        {
            int last = StepNames.Length - 1;
            nextBtn.Text = step == 0 ? "START" : step == last ? "FINISH" : "NEXT";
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

        // ---------- content helpers ----------

        void Heading(string text)
        {
            var t = Ui.Label(text, Ui.Text, true, Ui.HeadingSize);
            t.Margin = new Thickness(0, 0, 0, 16);
            t.HorizontalAlignment = HorizontalAlignment.Left;
            content.Children.Add(t);
        }

        TextBlock Para(string text) { return Para(text, Ui.Text, 10); }

        TextBlock Para(string text, Color color, int gapAfter)
        {
            var l = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = TextW,
                HorizontalAlignment = HorizontalAlignment.Left,
                Foreground = Ui.B(color),
                Margin = new Thickness(0, 0, 0, gapAfter),
            };
            content.Children.Add(l);
            return l;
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
            l.Text = prefix + text;
            l.IsVisible = true;
        }

        FlatButton AddButton(string text, bool primary)
        {
            var b = new FlatButton(text, primary) { Margin = new Thickness(0, 8, 0, 12), HorizontalAlignment = HorizontalAlignment.Left };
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
            Para("  1. Turn on Developer Mode on the headset\n" +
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
            Para("1. Open Steam Settings > System.\n\n" +
                 "2. Turn on Developer Mode. This allows SSH, adb and remote desktop.\n\n" +
                 "3. In the list on the left, scroll down to Developer. Near the bottom of that page, choose Set User Password.\n\n" +
                 "4. Pick a password and remember it. You'll type it once in a later step, and the headset asks for it when a command uses sudo.",
                 Ui.Text, 14);
            var link = new TextBlock
            {
                Text = "Valve's guide: Steam Frame developer setup",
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
                Content = "I've turned on Developer Mode and set a password",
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

            var lbl = Ui.Label("NAME OR IP", Ui.Muted, true);
            lbl.Margin = new Thickness(0, 0, 10, 0);
            hostInputBox = Ui.MakeInput(Ui.UiSize);
            hostInputBox.Text = hostName;
            hostInputBox.Width = 230;
            hostInputBox.Margin = new Thickness(0, 0, 8, 0);
            hostInputBox.AddHandler(KeyDownEvent, delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter || e.Key == Key.Return) { e.Handled = true; Search(); }
            }, RoutingStrategies.Tunnel);
            var search = new FlatButton("Search", false);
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
                Set(findStatus1, "fail", "\"" + input + "\" doesn't look like a host name or IP address.");
                findStatus2.IsVisible = false;
                Set(findHint, "info", "Use the headset's name (like frame.local) or its IP address (like 192.168.1.50).");
                return;
            }
            var names = Ssh.SearchNames(input);
            int seq = ++searchSeq;
            Set(findStatus1, "wait", "Looking for " + input + " ...");
            findStatus2.IsVisible = false;
            findHint.IsVisible = false;

            OffThread(() => Ssh.FindHost(names), r =>
            {
                if (seq != searchSeq) return;
                if (r == null || r.Ip == null)
                {
                    Set(findStatus1, "fail", "Couldn't find \"" + input + "\" on the network.");
                    Set(findHint, "info", "Check the headset is on, awake, and on the same Wi-Fi as this computer, then click Search. " +
                        "If it still isn't found, type its IP address instead: it's in the headset's Wi-Fi settings, or your router's list of devices." +
                        "\n\nNames ending in .local need mDNS: on most desktops that's Avahi (the avahi-daemon and nss-mdns packages).");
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

        void BuildPc()
        {
            Heading("Set up SSH on this computer");
            Para("This step:", Ui.Text, 6);
            Para("- checks that the SSH client (OpenSSH) is installed\n\n" +
                 "- creates an SSH key for this computer if it doesn't have one. The key is how the headset recognises this computer, " +
                 "so it doesn't ask for the password every time.\n\n" +
                 "- adds a shortcut called \"frame\" to your SSH settings (~/.ssh/config), pointing at steamos@" +
                 hostName + ". The old file is backed up first.", Ui.Muted, 14);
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
                string script, marker;
                try
                {
                    var dir = AppInfo.CacheDir;
                    script = Path.Combine(dir, "setup-key.sh");
                    marker = Path.Combine(dir, "setup-key.result");
                    File.WriteAllText(script, SetupKeyScript.Text.Replace("\r\n", "\n"));
                    File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    if (File.Exists(marker)) File.Delete(marker);
                }
                catch (Exception ex) { Set(result, "fail", "Couldn't prepare the key script: " + ex.Message); return; }

                var err = Terminal.Open(new List<string> { "bash", script, Ssh.Alias, marker });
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
            Set(Status(), "ok", "SSH is set up on this computer");
            Set(Status(), "ok", "This computer logs in without a password");
            content.Children.Add(new Border { Height = 10 });
            Para("Using Framenal:", Ui.Text, 6);
            Para("- Type a command at the bottom and press Enter. The output appears in the big box.\n\n" +
                 "- Commands that need a real terminal (sudo, installers that ask questions, live programs like top) open in their own window by themselves. Ctrl+Enter forces a window; Ctrl+Shift+Enter forces running here.\n\n" +
                 "- If you're in another window when a long command finishes, Framenal pops up a notification. If the headset sleeps, it reconnects by itself.\n\n" +
                 "- Quick commands are on the right. Edit list adds your own.\n\n" +
                 "- Shell opens a full terminal on the headset.\n\n" +
                 "- Setup, in the top bar, runs this again.", Ui.Muted, 10);
        }

    }

    // The Linux version of src/setup-key.ps1: run in a terminal window, it copies this computer's SSH key to
    // the headset, asking for the headset password once. Arguments: host, marker file to write when done.
    static class SetupKeyScript
    {
        public const string Text = @"#!/usr/bin/env bash
# Copies this computer's SSH key to the Steam Frame so Framenal can run commands without a password.
# Asks for the headset password once (set on the headset under Settings > Developer > Set User Password).
host=""${1:-frame}""
marker=""$2""
printf '\033]0;Framenal - copy key to headset\007'

finish() {
    printf '\n%b\n\n' ""$1""
    [ -n ""$marker"" ] && echo ""$2"" > ""$marker""
    read -r -p 'Press Enter to close this window' _
    exit 0
}

# The host must be a plain name or address, never something ssh could read as an option.
valid='^[]A-Za-z0-9_.@:%[][]A-Za-z0-9_.@:%[-]*$'  # ']' first and '-' last are literal in a bracket
[[ ""$host"" =~ $valid ]] || finish ""\033[31m'$host' isn't a valid headset name.\033[0m"" 1

keyfile=""$HOME/.ssh/framenal_ed25519.pub""
if [ ! -f ""$keyfile"" ]; then
    echo ""Creating Framenal's SSH key...""
    mkdir -p ""$HOME/.ssh"" && chmod 700 ""$HOME/.ssh""
    ssh-keygen -q -t ed25519 -N '' -C framenal -f ""$HOME/.ssh/framenal_ed25519""
fi

# Send only the key type and key data, not the comment (a comment could contain quotes).
read -r ktype kdata _ < ""$keyfile""
if ! [[ ""$ktype"" =~ ^ssh-[a-z0-9-]+$ && ""$kdata"" =~ ^[A-Za-z0-9+/=]+$ ]]; then
    finish ""\033[31mThe SSH key in $keyfile doesn't look right.\033[0m"" 1
fi

remote=""mkdir -p ~/.ssh
touch ~/.ssh/authorized_keys
grep -qF '$kdata' ~/.ssh/authorized_keys || echo '$ktype $kdata framenal' >> ~/.ssh/authorized_keys
chmod go-w ~
chmod 700 ~/.ssh
chmod 600 ~/.ssh/authorized_keys
echo 'Key installed.'""

printf '\n\033[33mConnecting to the headset (%s).\033[0m\n' ""$host""
echo ""Type the headset password when asked and press Enter. It won't show as you type.""
echo
ssh -o StrictHostKeyChecking=accept-new -- ""$host"" ""$remote""
code=$?
if [ $code -eq 0 ]; then
    finish '\033[32mDone. This computer can now log in to the headset without a password.\033[0m' 0
else
    finish ""\033[31mThat didn't work (exit code $code). Check the password and try again.\033[0m"" $code
fi
";
    }
}
