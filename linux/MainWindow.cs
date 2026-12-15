// Framenal for Linux: the main window. Mirrors src/Framenal.cs and src/Smarts.cs on Windows.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Framenal
{
    partial class MainWindow : Window
    {
        const int MaxOutputChars = 400000;

        // Header
        FlatButton connectBtn, shellBtn, setupBtn;
        TextBox hostBox;
        Dot statusDot;
        TextBlock statusLabel;

        // Body
        ScrollViewer outputScroll;
        SelectableTextBlock output;
        StackPanel quickList;
        TextBox cmdBox;
        FlatButton runBtn, stopBtn, copyBtn, clearBtn;

        SshRun run;  // the command running in the output pane, or null
        Settings settings;
        readonly CommandHistory history = new CommandHistory();

        readonly string commandsFile;
        readonly string settingsFile;

        // Output arrives on background threads; it's queued and drawn in batches.
        readonly ConcurrentQueue<KeyValuePair<string, Color>> pending = new ConcurrentQueue<KeyValuePair<string, Color>>();
        int flushQueued;
        int outputChars;

        // Reconnecting by itself
        DispatcherTimer watchTimer;
        bool watching;
        bool? lastReachable;
        readonly ReachWatch reach = new ReachWatch();

        public MainWindow()
        {
            var cfg = AppInfo.ConfigDir;
            commandsFile = Path.Combine(cfg, "commands.txt");
            settingsFile = Path.Combine(cfg, "settings.txt");
            settings = Settings.Load(settingsFile);
            L.Use(settings.Language, null);

            Title = "Framenal";
            Icon = AppInfo.Icon;
            Width = 1140;
            Height = 740;
            MinWidth = 1020;
            MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Ui.B(Ui.Bg);
            FontFamily = Ui.Font;
            FontSize = Ui.UiSize;
            if (L.Rtl) FlowDirection = FlowDirection.RightToLeft;

            var root = new DockPanel();
            var header = BuildHeader();
            var bottom = BuildBottom();
            var quick = BuildQuickPanel();
            var main = BuildOutput();
            DockPanel.SetDock(header, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            DockPanel.SetDock(quick, Dock.Right);
            root.Children.Add(header);
            root.Children.Add(bottom);
            root.Children.Add(quick);
            root.Children.Add(main);
            Content = root;

            hostBox.Text = settings.Host;
            LoadQuickCommands();

            Opened += delegate
            {
                Append(SshRun.Intro1, Ui.Amber);
                Append(SshRun.Intro2, Ui.Muted);
                cmdBox.Focus();
                if (settings.SetupDone) TestConnection();
                else Dispatcher.UIThread.Post(OpenSetup); // first launch: walk through connecting
                StartWatching();
                if (settings.AutoUpdateCheck) CheckForUpdates(false);
            };
            Closing += delegate
            {
                if (watchTimer != null) watchTimer.Stop();
                SaveSettings();
                if (run != null) run.Kill();
            };
        }

        // ---------- layout ----------

        Control BuildHeader()
        {
            var logo = new Image { Source = AppInfo.Logo, Width = 46, Height = 46, Margin = new Thickness(16, 0, 12, 0), FlowDirection = FlowDirection.LeftToRight };
            RenderOptions.SetBitmapInterpolationMode(logo, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
            var title = Ui.Label("FRAMENAL", Ui.Text, true, Ui.TitleSize);
            statusDot = new Dot { Margin = new Thickness(12, 0, 4, 0) };
            var name = Ui.Label("STEAM FRAME", Ui.Text, true);

            connectBtn = new FlatButton(L.T("CONNECT"), true) { Margin = new Thickness(6, 0, 12, 0) };
            connectBtn.Click += delegate { TestConnection(); };
            ToolTip.SetTip(connectBtn, L.T("Check the headset is reachable and the SSH key works."));

            statusLabel = Ui.Label(L.T("not checked"), Ui.Muted);
            statusLabel.TextTrimming = TextTrimming.CharacterEllipsis;

            var hostLabel = Ui.Label(L.T("HOST"), Ui.Muted, true);
            hostLabel.Margin = new Thickness(12, 0, 6, 0);
            hostBox = Ui.MakeInput(Ui.UiSize);
            hostBox.Width = 130;
            hostBox.FlowDirection = FlowDirection.LeftToRight;
            hostBox.Margin = new Thickness(0, 0, 14, 0);
            ToolTip.SetTip(hostBox, L.T("SSH host: 'frame' (from your SSH config), or steamos@<ip address>"));

            shellBtn = new FlatButton(L.T("Shell"), false) { Margin = new Thickness(0, 0, 8, 0) };
            shellBtn.Click += delegate { OpenShell(); };
            ToolTip.SetTip(shellBtn, L.T("Open a full interactive SSH session in its own window."));

            setupBtn = new FlatButton(L.T("Setup"), false) { Margin = new Thickness(0, 0, 16, 0) };
            setupBtn.Click += delegate { OpenSetup(); };
            ToolTip.SetTip(setupBtn, L.T("Walk through connecting this computer to the headset (Developer Mode, SSH, password-free login)."));

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,Auto,*,Auto,Auto,Auto,Auto") };
            Control[] cells = { logo, title, statusDot, name, connectBtn, statusLabel, hostLabel, hostBox, shellBtn, setupBtn };
            for (int i = 0; i < cells.Length; i++)
            {
                Grid.SetColumn(cells[i], i);
                cells[i].VerticalAlignment = VerticalAlignment.Center;
                grid.Children.Add(cells[i]);
            }

            var panel = new DockPanel { Height = 76 };
            panel.Children.Add(Ui.Rule(Ui.Line, Dock.Bottom));
            panel.Children.Add(grid);
            return panel;
        }

        Control BuildOutput()
        {
            output = new SelectableTextBlock
            {
                FontFamily = Ui.Font,
                FontSize = Ui.MonoSize,
                Foreground = Ui.B(Ui.Text),
                TextWrapping = TextWrapping.NoWrap,
                SelectionBrush = Ui.B(Ui.LineAccent),
            };
            outputScroll = new ScrollViewer
            {
                Content = output,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Margin = new Thickness(22, 20, 18, 18),
                FlowDirection = FlowDirection.LeftToRight, // commands and their output stay left to right
            };
            var holder = new Panel();
            holder.Children.Add(new DashedFrame());
            holder.Children.Add(outputScroll);
            return holder;
        }

        Control BuildQuickPanel()
        {
            var title = new DockPanel { Height = 40 };
            title.Children.Add(Ui.Rule(Ui.LineAccent, Dock.Bottom));
            var tl = Ui.Label(L.T("QUICK COMMANDS"), Ui.Muted);
            tl.Margin = new Thickness(16, 0, 0, 0);
            title.Children.Add(tl);
            DockPanel.SetDock(title, Dock.Top);

            quickList = new StackPanel { Margin = new Thickness(16, 14, 4, 8), Spacing = 6 };
            var scroll = new ScrollViewer { Content = quickList, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

            var add = new FlatButton(L.T("Add"), false);
            add.Click += delegate { AddQuickCommand(); };
            ToolTip.SetTip(add, L.T("Add a quick command (what's in the command box is filled in)."));
            var edit = new FlatButton(L.T("Edit list"), false);
            edit.Click += delegate { EditQuickCommands(); };
            ToolTip.SetTip(edit, L.T("Edit, reorder or delete quick commands.") + "\n" + commandsFile);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Height = 52,
                Margin = new Thickness(16, 0, 0, 0),
                Children = { add, edit },
            };
            var foot = new StackPanel { Children = { buttons, BuildVersionLink(), BuildLanguageLink() } };
            DockPanel.SetDock(foot, Dock.Bottom);

            var panel = new DockPanel { Width = 260 };
            panel.Children.Add(Ui.Rule(Ui.Line, Dock.Left));
            panel.Children.Add(title);
            panel.Children.Add(foot);
            panel.Children.Add(scroll);
            return panel;
        }

        Control BuildBottom()
        {
            var prompt = Ui.Label(">", Ui.Amber, true, Ui.TitleSize);
            prompt.Margin = new Thickness(16, 0, 10, 0);
            prompt.FlowDirection = FlowDirection.LeftToRight;

            cmdBox = Ui.MakeInput(Ui.CmdSize);
            cmdBox.Margin = new Thickness(0, 0, 12, 0);
            cmdBox.FlowDirection = FlowDirection.LeftToRight;
            cmdBox.AddHandler(KeyDownEvent, CmdBox_KeyDown, RoutingStrategies.Tunnel);
            ToolTip.SetTip(cmdBox, L.T("Enter = run (opens a window by itself when the command needs a terminal).\n" +
                "Ctrl+Enter = always in its own window.  Ctrl+Shift+Enter = always here.  Up/Down = history."));

            runBtn = new FlatButton(L.T("RUN"), true) { Margin = new Thickness(0, 0, 8, 0) };
            runBtn.Click += delegate { RunTyped(false, false); };
            stopBtn = new FlatButton(L.T("Stop"), false) { Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
            stopBtn.Click += delegate { if (run != null) run.Stop(); };
            copyBtn = new FlatButton(L.T("Copy"), false) { Margin = new Thickness(0, 0, 8, 0) };
            copyBtn.Click += delegate { CopyOutput(); };
            ToolTip.SetTip(copyBtn, L.T("Copy the selected output, or all of it if nothing is selected."));
            clearBtn = new FlatButton(L.T("Clear"), false) { Margin = new Thickness(0, 0, 16, 0) };
            clearBtn.Click += delegate { ClearOutput(); };

            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto,Auto") };
            Control[] cells = { prompt, cmdBox, runBtn, stopBtn, copyBtn, clearBtn };
            for (int i = 0; i < cells.Length; i++)
            {
                Grid.SetColumn(cells[i], i);
                cells[i].VerticalAlignment = VerticalAlignment.Center;
                grid.Children.Add(cells[i]);
            }
            var panel = new DockPanel { Height = 60 };
            panel.Children.Add(Ui.Rule(Ui.Line, Dock.Top));
            panel.Children.Add(grid);
            return panel;
        }

        // ---------- settings & quick commands ----------

        void SaveSettings()
        {
            settings.Host = (hostBox.Text ?? "").Trim();
            settings.Save(settingsFile);
        }

        // "Language: English" under the version link. Picking one saves it and restarts Framenal in it.
        Control BuildLanguageLink()
        {
            var link = Ui.Label(L.T("Language") + ": " + L.Names[Array.IndexOf(L.Codes, L.Code)], Ui.Dim);
            link.Cursor = new Cursor(StandardCursorType.Hand);
            link.Margin = new Thickness(16, 0, 0, 10);
            link.PointerEntered += delegate { link.Foreground = Ui.B(Ui.Muted); };
            link.PointerExited += delegate { link.Foreground = Ui.B(Ui.Dim); };
            var menu = new ContextMenu();
            for (int i = -1; i < L.Codes.Length; i++)
            {
                string code = i < 0 ? "" : L.Codes[i];
                var item = new MenuItem { Header = (code == settings.Language ? "● " : "   ") + (i < 0 ? L.T("Same as the system") : L.Names[i]) };
                item.Click += delegate
                {
                    if (code == settings.Language) return;
                    settings.Language = code;
                    SaveSettings();
                    try { System.Diagnostics.Process.Start(Environment.ProcessPath); Close(); } catch { }
                };
                menu.Items.Add(item);
            }
            link.ContextMenu = menu;
            link.PointerReleased += delegate { menu.Open(link); };
            return link;
        }

        void LoadQuickCommands()
        {
            quickList.Children.Clear();
            try
            {
                foreach (var qc in QuickCommands.Load(commandsFile))
                {
                    var b = new FlatButton(L.T(qc.Label), false); // the default list's labels are translated, the user's own aren't
                    if (qc.InWindow) b.Badge = ((char)0x2197).ToString(); // north-east arrow: opens in its own window
                    b.AlignLeft = true;
                    b.Bold = false;
                    b.Width = 218;
                    b.HorizontalAlignment = HorizontalAlignment.Left;
                    b.Click += delegate { QuickButton_Click(qc); };
                    ToolTip.SetTip(b, qc.Command + (qc.InWindow ? "\n" + L.T("(opens in its own window)") : ""));
                    quickList.Children.Add(b);
                }
                if (quickList.Children.Count == 0) quickList.Children.Add(Ui.Label(L.T("No quick commands yet"), Ui.Muted));
            }
            catch (Exception ex)
            {
                Append(L.F("Couldn't read commands.txt: {0}", ex.Message) + "\n", Ui.ErrText);
            }
        }

        async void QuickButton_Click(QuickCommand qc)
        {
            if (qc.Confirm)
            {
                bool yes = await Dialog.Confirm(this, L.F("Run \"{0}\" on the headset?", L.T(qc.Label)) + "\n\n" + qc.Command);
                if (!yes) return;
            }
            RunCommand(qc.Command, qc.InWindow);
        }

        // ---------- command box ----------

        void CmdBox_KeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0;
            bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            if (e.Key == Key.Enter || e.Key == Key.Return)
            {
                e.Handled = true;
                if (ctrl && shift) RunTyped(false, true);   // force: run here
                else RunTyped(ctrl, false);                 // Ctrl = force a window
            }
            else if ((e.Key == Key.Up || e.Key == Key.Down) && history.Any)
            {
                e.Handled = true;
                cmdBox.Text = e.Key == Key.Up ? history.Up() : history.Down();
                cmdBox.CaretIndex = cmdBox.Text.Length;
            }
        }

        void RunTyped(bool inWindow, bool forceHere)
        {
            var cmd = (cmdBox.Text ?? "").Trim();
            if (cmd.Length == 0) return;
            history.Add(cmd);
            cmdBox.Text = "";
            if (!inWindow && !forceHere)
            {
                var reason = TtyDetect.Reason(cmd);
                if (reason != null)
                {
                    Append("\n" + L.F("({0}, so this opens in its own window. Ctrl+Shift+Enter runs it here instead.)", reason), Ui.Muted);
                    inWindow = true;
                }
            }
            RunCommand(cmd, inWindow);
        }

        // ---------- running commands ----------

        string Host()
        {
            var h = (hostBox.Text ?? "").Trim();
            if (h.Length == 0) { h = "frame"; hostBox.Text = h; }
            return h;
        }

        void RunCommand(string command, bool inWindow)
        {
            command = command.Trim();
            if (command.Length == 0) return;
            var host = Host();
            if (!Ssh.IsSafeHost(host))
            {
                Append(SshRun.InvalidHost(host), Ui.ErrText);
                return;
            }
            SaveSettings();

            if (inWindow)
            {
                Append("\n" + host + " $ " + command + "   " + L.T("(opened in a new window)") + "\n", Ui.Amber);
                StartWindow(new List<string> { Ssh.SshPath(), "-t", "--", host, SshRun.ForWindow(command) });
                return;
            }
            if (run != null)
            {
                Append(L.T("A command is still running. Press Stop first.\n"), Ui.ErrText);
                return;
            }

            Append("\n" + host + " $ " + command + "\n", Ui.Amber);
            var r = new SshRun(command);
            try
            {
                r.Start(host, delegate(string text, bool err) { Append(text, err ? Ui.ErrText : Ui.Text); },
                    delegate(int code) { Dispatcher.UIThread.Post(delegate { Finished(r, code); }); });
            }
            catch (Exception ex)
            {
                Append(L.F("Couldn't start ssh: {0}", ex.Message) + "\n" +
                       L.T("Is the SSH client installed? Click Setup to check.") + "\n", Ui.ErrText);
                return;
            }
            run = r;
            SetRunning(true);
        }

        void Finished(SshRun r, int code)
        {
            run = null;
            SetRunning(false);
            var o = r.Judge(code);
            Append(o.Note, Ui.Dim);
            if (o.Status != null) SetStatus(o.Status, Ui.Of(o.StatusTone));
            if (o.Message != null) Append(o.Message, Ui.Of(o.MessageTone));
            if (o.Reachable.HasValue) lastReachable = o.Reachable;
            if (o.RerunInWindow) RunCommand(r.Command, true);
            else if (o.Notify) NotifyIfBackground(r, code);
        }

        void SetRunning(bool running)
        {
            runBtn.IsEnabled = !running;
            stopBtn.IsEnabled = running;
        }

        void SetStatus(string text, Color color)
        {
            statusLabel.Text = L.T(text);
            statusDot.Color = color;
        }

        void TestConnection()
        {
            if (run != null) return;
            SetStatus("checking...", Ui.Amber);
            RunCommand(SshRun.TestCommand, false);
        }

        void OpenShell()
        {
            var host = Host();
            Append("\n" + L.F("Opening an interactive shell on {0} in a new window.", host) + "\n", Ui.Amber);
            if (!Ssh.IsSafeHost(host)) { Append(L.T("That isn't a valid headset name.\n"), Ui.ErrText); return; }
            StartWindow(new List<string> { Ssh.SshPath(), "--", host });
        }

        void StartWindow(List<string> argv)
        {
            var err = Terminal.Open(argv);
            if (err != null) Append(err + "\n", Ui.ErrText);
        }

        async void OpenSetup()
        {
            if (dialogOpen) return;
            dialogOpen = true;
            var wizard = new SetupWindow { Icon = Icon };
            await wizard.ShowDialog(this);
            dialogOpen = false;
            cmdBox.Focus();
            if (wizard.MarkDone)
            {
                settings.SetupDone = true;
                if (wizard.Finished) hostBox.Text = Ssh.Alias;
                SaveSettings();
            }
            TestConnection();
        }

        // ---------- notifications ----------

        void NotifyIfBackground(SshRun r, int code)
        {
            string title = r.NotifyTitle(code);
            if (title != null && !IsActive) Shell.Notify(title, r.ShortCommand, code != 0);
        }

        // ---------- reconnecting by itself ----------

        void StartWatching()
        {
            watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            watchTimer.Tick += delegate { WatchTick(); };
            watchTimer.Start();
        }

        void WatchTick()
        {
            if (watching) return;
            watching = true;
            string host = Host();
            Task.Run(delegate
            {
                bool reachable = reach.Check(host);
                Dispatcher.UIThread.Post(delegate { watching = false; OnReachability(reachable); });
            });
        }

        void OnReachability(bool reachable)
        {
            bool? before = lastReachable;
            lastReachable = reachable;
            if (before == null || before == reachable) return;

            if (!reachable)
            {
                SetStatus("offline (asleep?)", Ui.Red);
                Append(ReachWatch.Lost, Ui.Muted);
                return;
            }

            SetStatus("reconnecting...", Ui.Amber);
            string host = Host();
            Task.Run(delegate
            {
                bool ok;
                string status = ReachWatch.LoginStatus(host, out ok);
                Dispatcher.UIThread.Post(delegate
                {
                    SetStatus(status, ok ? Ui.Green : Ui.Red);
                    if (ok) Append(ReachWatch.Back, Ui.Muted);
                });
            });
        }

        // ---------- output ----------

        async void CopyOutput()
        {
            string text = !string.IsNullOrEmpty(output.SelectedText) ? output.SelectedText : output.Inlines.Text;
            var top = TopLevel.GetTopLevel(this);
            if (string.IsNullOrEmpty(text) || top == null || top.Clipboard == null) return;
            try { await top.Clipboard.SetTextAsync(text); } catch { }
        }

        void ClearOutput()
        {
            KeyValuePair<string, Color> drop;
            while (pending.TryDequeue(out drop)) { }
            output.Inlines.Clear();
            outputChars = 0;
        }

        // Safe from any thread.
        void Append(string text, Color color)
        {
            pending.Enqueue(new KeyValuePair<string, Color>(text, color));
            if (Interlocked.Exchange(ref flushQueued, 1) == 0)
                Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
        }

        void Flush()
        {
            Interlocked.Exchange(ref flushQueued, 0);
            var inlines = output.Inlines;
            KeyValuePair<string, Color> item;
            bool any = false;
            while (pending.TryDequeue(out item))
            {
                any = true;
                Run last = inlines.Count > 0 ? inlines[inlines.Count - 1] as Run : null;
                var lastBrush = last != null ? last.Foreground as SolidColorBrush : null;
                if (last != null && lastBrush != null && lastBrush.Color == item.Value) last.Text += item.Key;
                else inlines.Add(new Run(item.Key) { Foreground = Ui.B(item.Value) });
                outputChars += item.Key.Length;
            }
            if (!any) return;
            // Keep memory and layout time bounded on very long sessions: drop the oldest output.
            if (outputChars > MaxOutputChars)
            {
                int excess = outputChars - MaxOutputChars * 3 / 4;
                while (excess > 0 && inlines.Count > 0)
                {
                    var first = inlines[0] as Run;
                    int len = first != null && first.Text != null ? first.Text.Length : 0;
                    if (len <= excess || first == null)
                    {
                        inlines.RemoveAt(0);
                        outputChars -= len;
                        excess -= len;
                    }
                    else
                    {
                        // Cut at a line break so the top line isn't half a line.
                        int cut = first.Text.IndexOf('\n', excess);
                        cut = cut < 0 ? excess : cut + 1;
                        first.Text = first.Text.Substring(cut);
                        outputChars -= cut;
                        excess = 0;
                    }
                }
            }
            Dispatcher.UIThread.Post(delegate { outputScroll.ScrollToEnd(); }, DispatcherPriority.Background);
        }
    }
}
