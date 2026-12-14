// Framenal for Android: app entry points and the one screen.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Platform;
using Avalonia.Interactivity;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Renci.SshNet.Common;

namespace Framenal
{
    [Android.App.Application]
    class AndroidApp : AvaloniaAndroidApplication<App>
    {
        protected AndroidApp(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer) { }
    }

    [Activity(Label = "Framenal", Theme = "@style/Theme.AppCompat.NoActionBar", Icon = "@drawable/icon", MainLauncher = true,
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode | ConfigChanges.KeyboardHidden)]
    class MainActivity : AvaloniaMainActivity
    {
        protected override void OnResume()
        {
            base.OnResume();
            OffScreen.Activity = this;
            OffScreen.Away = false;
            OffScreen.StopKeepingRunning();
            if (OffScreen.Resumed != null) OffScreen.Resumed();
        }

        protected override void OnPause()
        {
            OffScreen.Away = true;
            if (OffScreen.Running != null) OffScreen.KeepRunning(OffScreen.Running); // still visible here, so Android allows it
            base.OnPause();
        }
    }

    class App : Avalonia.Application
    {
        public override void Initialize()
        {
            RequestedThemeVariant = ThemeVariant.Dark;
            Styles.Add(new FluentTheme());
            Ui.Apply(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            var single = ApplicationLifetime as ISingleViewApplicationLifetime;
            if (single != null) single.MainView = new MainView();
            base.OnFrameworkInitializationCompleted();
        }
    }

    class MainView : UserControl
    {
        public const double Touch = 44; // Android's minimum comfortable touch height, in dp

        static readonly string Dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string SettingsPath = Path.Combine(Dir, "settings.txt");

        readonly Remote remote = new Remote(Dir);
        readonly Settings settings = Settings.Load(SettingsPath);
        readonly TextBox hostBox = Input("Headset IP address, e.g. 192.168.1.50"), cmdBox = Input("Type a command");
        readonly SelectableTextBlock output = new SelectableTextBlock
        {
            FontFamily = Ui.Font, FontSize = Ui.MonoSize, Foreground = Ui.B(Ui.Text), TextWrapping = TextWrapping.Wrap
        };
        readonly ScrollViewer outputScroll = new ScrollViewer();
        readonly Dot dot = new Dot { Margin = new Thickness(0, 0, 8, 0) };
        readonly TextBlock status = Ui.Label("not connected", Ui.Muted);
        readonly FlatButton connectBtn = Big(new FlatButton("CONNECT", true)), runBtn = Big(new FlatButton("RUN", true)),
                            stopBtn = Big(new FlatButton("Stop", false)), setupBtn = Big(new FlatButton("Setup", false)),
                            shellBtn = Big(new FlatButton("Shell", false)),
                            commandsBtn = Big(new FlatButton("Commands", false)),
                            copyBtn = Big(new FlatButton("COPY", true)), clearBtn = Big(new FlatButton("Clear", false)),
                            updateBtn = Big(new FlatButton("Update", true) { IsVisible = false });
        static readonly string CommandsPath = Path.Combine(Dir, "commands.txt");
        readonly StackPanel quick = new StackPanel { Spacing = 8 };
        readonly TextBox listEditor = new TextBox
        {
            FontFamily = Ui.Font, FontSize = Ui.UiSize, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, IsVisible = false
        };
        readonly FlatButton editBtn = Big(new FlatButton("Edit list", false)), cancelEditBtn = Big(new FlatButton("Cancel", false)),
                            addBtn = Big(new FlatButton("Add", true));
        // Add one quick command: a name, a command (paste it in), and the two options the list file's ! and > stand for.
        readonly TextBox addName = Input("Name, e.g. Restart Steam"), addCommand = Input("Command (hold to paste)");
        readonly CheckBox addTerminal = new CheckBox { Content = "Run in the terminal (sudo, top)", Foreground = Ui.B(Ui.Text) },
                          addConfirm = new CheckBox { Content = "Ask before running", Foreground = Ui.B(Ui.Text) };
        readonly TextBlock addError = Ui.Label("", Ui.ErrText);
        StackPanel addForm;
        readonly SplitView drawer = new SplitView
        {
            DisplayMode = SplitViewDisplayMode.Overlay, PanePlacement = SplitViewPanePlacement.Right, OpenPaneLength = 300,
            PaneBackground = Ui.B(Ui.Bg), UseLightDismissOverlayMode = true
        };
        CancellationTokenSource running;
        bool busy;

        readonly Control main;

        public static FlatButton Big(FlatButton b) { b.Height = Touch; return b; }

        public static TextBox Input(string placeholder)
        {
            var box = Ui.MakeInput(Ui.CmdSize);
            box.Height = box.MinHeight = Touch;
            box.PlaceholderText = placeholder;
            // Commands, not prose: no auto-capitals or autocorrect from the phone keyboard.
            TextInputOptions.SetAutoCapitalization(box, false);
            TextInputOptions.SetShowSuggestions(box, false);
            return box;
        }

        // Hides what's typed in a box, on screen and from the phone keyboard: a password keyboard shows no suggestions
        // strip and learns nothing.
        public static void Secret(TextBox box, bool on)
        {
            box.PasswordChar = on ? '\u2022' : '\0';
            TextInputOptions.SetContentType(box, on ? TextInputContentType.Password : TextInputContentType.Normal);
            TextInputOptions.SetIsSensitive(box, on);
            // The keyboard only reads these when a box gains focus, so make it take a fresh look at a box that already has it.
            if (box.IsFocused)
            {
                InputMethod.SetIsInputMethodEnabled(box, false);
                InputMethod.SetIsInputMethodEnabled(box, true);
            }
        }

        // A button that leaves focus (and so the phone keyboard) where it is, for buttons used while typing.
        public static FlatButton KeepsKeyboard(FlatButton b) { b.Focusable = false; return b; }

        public MainView()
        {
            Background = Ui.B(Ui.Bg);
            hostBox.Text = settings.Host == "frame" ? "" : settings.Host; // "frame" is the PC apps' ssh shortcut; no shortcut here
            stopBtn.IsEnabled = false;

            connectBtn.Click += delegate { Connect(); };
            setupBtn.Click += delegate { OpenSetup(0); };
            shellBtn.Click += delegate { OpenTerminal(null); };
            runBtn.Click += delegate { RunTyped(); };
            stopBtn.Click += delegate { if (running != null) running.Cancel(); };
            cmdBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; RunTyped(); } };
            hostBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Connect(); } };

            editBtn.Click += delegate { if (listEditor.IsVisible) SaveList(); else if (addForm.IsVisible) SaveAdd(); else EditList(); };
            addBtn.Click += delegate { StartAdd(); };
            addError.TextWrapping = TextWrapping.Wrap;
            addForm = new StackPanel { Spacing = 10, IsVisible = false, Children = {
                Ui.Label("Name", Ui.Muted, true), addName, Ui.Label("Command", Ui.Muted, true), addCommand, addTerminal, addConfirm, addError } };
            HoldForMenu(addCommand, new MenuItem[] { Item("Paste", delegate { addCommand.Paste(); }), Item("Select all", delegate { addCommand.SelectAll(); }) });
            HoldForMenu(addName, new MenuItem[] { Item("Paste", delegate { addName.Paste(); }) });
            cancelEditBtn.Click += delegate { ShowList(); };
            LoadQuickCommands();

            outputScroll.Content = output;
            outputScroll.Padding = new Thickness(10);
            // Selecting output shows a COPY button over it, like Android's own text selection.
            copyBtn.IsVisible = false;
            copyBtn.HorizontalAlignment = HorizontalAlignment.Right;
            copyBtn.VerticalAlignment = VerticalAlignment.Top;
            copyBtn.Margin = new Thickness(0, 6, 6, 0);
            output.PropertyChanged += delegate(object s, AvaloniaPropertyChangedEventArgs e)
            {
                if (e.Property == SelectableTextBlock.SelectionEndProperty || e.Property == SelectableTextBlock.SelectionStartProperty)
                    copyBtn.IsVisible = !string.IsNullOrEmpty(output.SelectedText);
            };
            var outputBox = new Border { BorderBrush = Ui.B(Ui.LineAccent), BorderThickness = new Thickness(1),
                                         Child = new Panel { Children = { outputScroll, copyBtn } } };

            var title = Row(new StackPanel { Orientation = Orientation.Horizontal, Children = {
                Ui.Label("Framenal", Ui.Amber, true, Ui.HeadingSize), new Border { Width = 16 }, dot, status } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { updateBtn, shellBtn, setupBtn } });
            var hostRow = Row(hostBox, connectBtn);
            var top = new Grid { Children = { title, hostRow } };
            // Right-handed: everyday buttons sit bottom right under the thumb, RUN in the corner, Stop next to it.
            foreach (var b in new[] { runBtn, stopBtn, copyBtn, clearBtn, commandsBtn }) KeepsKeyboard(b);
            TextInputOptions.SetReturnKeyType(cmdBox, TextInputReturnKeyType.Go);
            var runButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                                              Children = { clearBtn, commandsBtn, stopBtn } };
            runBtn.Width = 88;
            var bottom = new Grid { Margin = new Thickness(0, 10, 0, 0), ColumnSpacing = 8, RowSpacing = 8, Children = { runButtons, cmdBox, runBtn } };

            var root = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            top.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(top);
            root.Children.Add(bottom);
            root.Children.Add(outputBox);
            // The quick commands live in a drawer on the right: swipe in from the right edge, or tap Commands.
            var paneButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { addBtn, editBtn, cancelEditBtn } };
            cancelEditBtn.IsVisible = false;
            var pane = new DockPanel { Margin = new Thickness(14) };
            var paneTitle = Ui.Label("Quick commands", Ui.Amber, true, Ui.TitleSize);
            paneTitle.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(paneTitle, Dock.Top);
            DockPanel.SetDock(paneButtons, Dock.Bottom);
            paneButtons.Margin = new Thickness(0, 12, 0, 0);
            pane.Children.Add(paneTitle);
            pane.Children.Add(paneButtons);
            pane.Children.Add(new Panel { Children = { new ScrollViewer { Content = quick }, listEditor, new ScrollViewer { Content = addForm, Background = Ui.B(Ui.Bg), [!IsVisibleProperty] = addForm[!IsVisibleProperty] } } });
            drawer.Pane = new Border { BorderBrush = Ui.B(Ui.LineAccent), BorderThickness = new Thickness(1, 0, 0, 0), Child = pane };
            drawer.Content = root;
            commandsBtn.Click += delegate { drawer.IsPaneOpen = true; };
            EdgeSwipeOpens(drawer);
            try { foreach (var line in File.ReadAllLines(HistoryPath).Reverse()) Remember(line, false); } catch { } // none yet
            HoldForMenu(cmdBox, new MenuItem[] { recentMenu,
                Item("Paste", delegate { cmdBox.Paste(); }), Item("Copy", delegate { cmdBox.Copy(); }),
                Item("Cut", delegate { cmdBox.Cut(); }), Item("Select all", delegate { cmdBox.SelectAll(); }) });
            HoldForMenu(output, new MenuItem[] {
                Item("Copy", delegate { output.Copy(); }), Item("Select all", delegate { output.SelectAll(); }) });
            copyBtn.Click += delegate
            {
                output.Copy();
                output.ClearSelection();
                copyBtn.IsVisible = false;
            };
            clearBtn.Click += delegate { output.Inlines.Clear(); };
            // Portrait stacks the title over the address and the command box over its buttons; landscape puts each pair
            // side by side to save height; wide screens (tablets) keep the commands drawer open beside the output.
            SizeChanged += delegate
            {
                bool wide = Bounds.Width > Bounds.Height;
                SideBySide(top, title, hostRow, wide);
                // Portrait: buttons in a row over the command box, RUN beside the box. Landscape: one row, RUN last.
                bottom.RowDefinitions = new RowDefinitions(wide ? "Auto" : "Auto,Auto");
                bottom.ColumnDefinitions = new ColumnDefinitions(wide ? "*,Auto,Auto" : "*,Auto");
                Grid.SetRow(runButtons, 0); Grid.SetColumn(runButtons, wide ? 1 : 0); Grid.SetColumnSpan(runButtons, wide ? 1 : 2);
                Grid.SetRow(cmdBox, wide ? 0 : 1); Grid.SetColumn(cmdBox, 0);
                Grid.SetRow(runBtn, wide ? 0 : 1); Grid.SetColumn(runBtn, wide ? 2 : 1);
                hostRow.Margin = wide ? new Thickness(16, 0, 0, 0) : new Thickness(0, 10, 0, 0);
                bool tablet = Bounds.Width >= 900;
                drawer.DisplayMode = tablet ? SplitViewDisplayMode.Inline : SplitViewDisplayMode.Overlay;
                drawer.IsPaneOpen = tablet;
                commandsBtn.IsVisible = !tablet;
            };
            main = drawer;
            Content = drawer;

            Append("Framenal " + AppVersion.Current + " - runs commands on your Steam Frame over SSH.\n" +
                   "Put the phone on the same Wi-Fi as the headset, type the headset's IP address and tap Connect.\n" +
                   "(On the headset: Settings > Developer, with Developer Mode on.)\n", Ui.Muted);
            if (settings.AutoUpdateCheck) CheckForUpdate();
            StartWatching();
            if (!settings.SetupDone) OpenSetup(0);
            else if (hostBox.Text.Length > 0) Connect();
        }

        // Asks GitHub for the newest Android release (tag android-vX.Y.Z, pre-releases too). If it's newer, an Update button
        // opens its page, where the APK downloads; Android itself installs it over this one.
        async void CheckForUpdate()
        {
            try
            {
                string json;
                using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Framenal-Android/" + AppVersion.Current);
                    json = await http.GetStringAsync("https://api.github.com/repos/" + Updater.Repo + "/releases?per_page=30");
                }
                foreach (var r in (List<object>)MiniJson.Parse(json))
                {
                    var rel = (Dictionary<string, object>)r;
                    string tag = rel["tag_name"] as string ?? "";
                    if (!tag.StartsWith("android-v")) continue; // the newest Android release comes first
                    string version = tag.Substring(9);
                    if (Updater.Compare(version, AppVersion.Current) <= 0) return;
                    string page = rel["html_url"] as string;
                    updateBtn.Text = "Update " + version;
                    updateBtn.Click += delegate { var t = TopLevel.GetTopLevel(this); if (t != null) t.Launcher.LaunchUriAsync(new Uri(page)); };
                    updateBtn.IsVisible = true;
                    Append("Framenal for Android " + version + " is out. Tap Update to download it.\n", Ui.Amber);
                    return;
                }
            }
            catch { } // shortcut: no network or GitHub down means no hint this time; it checks again next launch
        }

        // Swipe left from the right side of the screen to open the drawer, swipe right to close it. The open swipe starts
        // a little in from the edge, because the very edge belongs to Android's back gesture.
        void EdgeSwipeOpens(SplitView view)
        {
            Point? start = null;
            bool swiped = false;
            AddHandler(PointerPressedEvent, delegate(object s, PointerPressedEventArgs e)
            {
                var p = e.GetPosition(this);
                swiped = false;
                start = Content == main && (view.IsPaneOpen || p.X > Bounds.Width * 0.8) ? p : (Point?)null;
            }, RoutingStrategies.Tunnel, true);
            AddHandler(PointerMovedEvent, delegate(object s, PointerEventArgs e)
            {
                if (start == null || view.DisplayMode == SplitViewDisplayMode.Inline) return;
                var d = e.GetPosition(this) - start.Value;
                if (Math.Abs(d.X) < 60 || Math.Abs(d.Y) > Math.Abs(d.X)) return;
                if (d.X < 0 != view.IsPaneOpen) { view.IsPaneOpen = d.X < 0; swiped = true; }
                start = null;
            }, RoutingStrategies.Tunnel, true);
            // The finger lifting after a swipe isn't a tap: don't let it close the drawer it just opened, or tap a button.
            AddHandler(PointerReleasedEvent, delegate(object s, PointerReleasedEventArgs e)
            {
                start = null;
                if (swiped) { swiped = false; e.Handled = true; }
            }, RoutingStrategies.Tunnel, true);
        }

        // Press and hold shows Paste / Copy, like other Android apps.
        public static void HoldForMenu(Control target, MenuItem[] items)
        {
            var menu = new MenuFlyout();
            foreach (var i in items) menu.Items.Add(i);
            target.AddHandler(HoldingEvent, delegate(object s, HoldingRoutedEventArgs e)
            {
                if (e.HoldingState != HoldingState.Started) return;
                e.Handled = true;
                menu.ShowAt(target, true);
            }, RoutingStrategies.Bubble, true);
        }

        public static MenuItem Item(string text, Action act)
        {
            var m = new MenuItem { Header = text, MinHeight = Touch };
            m.Click += delegate { act(); };
            return m;
        }

        // commands.txt in the app's own storage, written with the default list the first time.
        void LoadQuickCommands()
        {
            quick.Children.Clear();
            List<QuickCommand> list;
            try { list = QuickCommands.Load(CommandsPath); }
            catch (Exception ex) { Append("Couldn't read the quick commands: " + ex.Message + "\n", Ui.ErrText); return; }
            foreach (var qc in list)
            {
                var b = Big(new FlatButton(qc.Label, false) { AlignLeft = true, HorizontalAlignment = HorizontalAlignment.Stretch });
                b.Width = double.NaN;
                var item = qc;
                IDisposable confirmTimer = null;
                b.Click += delegate
                {
                    // ! commands ask first: the first tap arms the button for 3 seconds, the second runs it.
                    if (item.Confirm && confirmTimer == null)
                    {
                        b.Text = "Tap again: " + item.Label;
                        confirmTimer = DispatcherTimer.RunOnce(delegate { b.Text = item.Label; confirmTimer = null; }, TimeSpan.FromSeconds(3));
                        return;
                    }
                    if (confirmTimer != null) { confirmTimer.Dispose(); confirmTimer = null; b.Text = item.Label; }
                    if (drawer.DisplayMode == SplitViewDisplayMode.Overlay) drawer.IsPaneOpen = false; // tablets keep it open
                    if (item.InWindow) OpenTerminal(item.Command); else RunCommand(item.Command);
                };
                quick.Children.Add(b);
            }
        }

        void EditList()
        {
            try { listEditor.Text = File.ReadAllText(CommandsPath); } catch { listEditor.Text = QuickCommands.DefaultFileText(); }
            listEditor.IsVisible = cancelEditBtn.IsVisible = true;
            addBtn.IsVisible = false;
            editBtn.Text = "Save";
        }

        // Opens the Add form, with whatever's in the command box already filled in.
        void StartAdd()
        {
            addName.Text = "";
            addCommand.Text = (cmdBox.Text ?? "").Trim();
            addTerminal.IsChecked = addConfirm.IsChecked = false;
            addError.IsVisible = false;
            addForm.IsVisible = cancelEditBtn.IsVisible = true;
            addBtn.IsVisible = false;
            editBtn.Text = "Save";
            addName.Focus();
        }

        void SaveAdd()
        {
            string why = QuickCommands.Add(CommandsPath, addName.Text, addCommand.Text, addConfirm.IsChecked == true, addTerminal.IsChecked == true);
            if (why != null) { addError.Text = why; addError.IsVisible = true; return; }
            LoadQuickCommands();
            ShowList();
        }

        void SaveList()
        {
            try { File.WriteAllText(CommandsPath, listEditor.Text ?? ""); }
            catch (Exception ex) { Append("Couldn't save the quick commands: " + ex.Message + "\n", Ui.ErrText); return; }
            LoadQuickCommands();
            ShowList();
        }

        void ShowList()
        {
            listEditor.IsVisible = cancelEditBtn.IsVisible = addForm.IsVisible = false;
            addBtn.IsVisible = true;
            editBtn.Text = "Edit list";
        }

        // Fit between the phone's own bars and above its keyboard, whatever their size: Android draws apps edge to edge
        // (under the status bar, the navigation bar and the keyboard), so pad by what each phone reports.
        // MainView holds every screen (terminal, setup), so this covers them all.
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            var top = TopLevel.GetTopLevel(this);
            if (top == null) return;
            var insets = top.InsetsManager;
            var pane = top.InputPane;
            Action fit = delegate
            {
                var safe = insets != null ? insets.SafeAreaPadding : default(Thickness);
                // Ask how big the keyboard is now, rather than trusting what each event says: Android sends some of them
                // mid-animation, and a stale "open" one left the screen raised with no keyboard showing.
                var keyboard = pane != null && pane.State == InputPaneState.Open ? pane.OccludedRect : default(Rect);
                // The keyboard's top edge, measured from the bottom of the window; the nav bar sits under the keyboard.
                double kb = keyboard.Height > 0 ? Math.Max(0, top.Bounds.Height - keyboard.Y) : 0;
                Padding = new Thickness(safe.Left, safe.Top, safe.Right, Math.Max(safe.Bottom, kb));
            };
            // After the event's own work is done (Android updates the keyboard state just after it tells us), and once more
            // when the keyboard's slide has finished.
            Action refit = delegate
            {
                Dispatcher.UIThread.Post(fit, DispatcherPriority.Background);
                DispatcherTimer.RunOnce(fit, TimeSpan.FromMilliseconds(400));
            };
            if (insets != null) insets.SafeAreaChanged += delegate { refit(); };
            if (pane != null)
                pane.StateChanged += delegate(object s, InputPaneStateEventArgs a)
                {
                    refit();
                    if (a.NewState == InputPaneState.Open) outputScroll.ScrollToEnd();
                };
            fit();
        }

        // A real terminal on the headset, optionally running a command in it first. Close comes back here.
        void OpenTerminal(string command)
        {
            if (!Ssh.IsSafeHost(Host)) { Append(SshRun.InvalidHost(Host), Ui.ErrText); return; }
            Content = new TerminalScreen(remote, Host, command, delegate { Content = main; });
        }

        // Swaps the screen for the setup wizard; it comes back with the headset's address once paired.
        void OpenSetup(int startStep)
        {
            Content = new Wizard(remote, Host, startStep, delegate(string host)
            {
                Content = main;
                if (host == null) return;
                hostBox.Text = host;
                settings.SetupDone = true;
                Connect();
            });
        }

        // Puts a over b (two rows) or a beside b (b on the right, sized to fit).
        static void SideBySide(Grid g, Control a, Control b, bool beside)
        {
            g.RowDefinitions = new RowDefinitions(beside ? "Auto" : "Auto,Auto");
            g.ColumnDefinitions = new ColumnDefinitions(beside ? (a is TextBox ? "*,Auto" : "Auto,*") : "*");
            Grid.SetRow(b, beside ? 0 : 1);
            Grid.SetColumn(b, beside ? 1 : 0);
        }

        public static DockPanel Row(Control fill, Control right)
        {
            var row = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            right.Margin = new Thickness(8, 0, 0, 0);
            row.Children.Add(right);
            row.Children.Add(fill);
            return row;
        }

        string Host
        {
            get { return (hostBox.Text ?? "").Trim(); }
        }

        void SetStatus(string text, Color color)
        {
            status.Text = text;
            status.Foreground = Ui.B(color);
            dot.Color = color;
        }

        // Runs slow network work off the UI thread, one thing at a time.
        async Task<bool> Work(string what, Action job)
        {
            if (busy) return false;
            busy = true;
            SetStatus(what, Ui.Amber);
            try { await Task.Run(job); return true; }
            catch (SshAuthenticationException)
            {
                SetStatus("needs pairing", Ui.Red);
                OpenSetup(3);
            }
            catch (Exception ex)
            {
                SetStatus("can't connect", Ui.Red);
                Append(ex.Message + "\nCheck the headset is awake, on the same Wi-Fi, and Developer Mode is on.\n", Ui.ErrText);
            }
            finally { busy = false; }
            return false;
        }

        async void Connect()
        {
            string host = Host;
            if (!Ssh.IsSafeHost(host) || host.Contains("@")) { Append(SshRun.InvalidHost(host), Ui.ErrText); return; }
            settings.Host = host;
            settings.Save(SettingsPath);
            if (await Work("connecting...", delegate { remote.Connect(host); }))
            {
                SetStatus("connected", Ui.Green);
                RunCommand(SshRun.TestCommand);
            }
        }

        void RunTyped()
        {
            var command = (cmdBox.Text ?? "").Trim();
            if (command.Length == 0 || !Ready()) return; // keep the text if it can't run yet
            cmdBox.Text = "";
            Remember(command, true);
            RunCommand(command);
        }

        // Hold the command box for Recent: the last commands typed, newest first, kept between launches.
        static readonly string HistoryPath = Path.Combine(Dir, "history.txt");
        readonly MenuItem recentMenu = new MenuItem { Header = "Recent", MinHeight = Touch, IsVisible = false };

        void Remember(string command, bool save)
        {
            var old = recentMenu.Items.OfType<MenuItem>().FirstOrDefault(m => (string)m.Tag == command);
            if (old != null) recentMenu.Items.Remove(old);
            var item = Item(command.Length > 40 ? command.Substring(0, 37) + "..." : command,
                            delegate { cmdBox.Text = command; cmdBox.CaretIndex = command.Length; cmdBox.Focus(); });
            item.Tag = command;
            recentMenu.Items.Insert(0, item);
            while (recentMenu.Items.Count > 10) recentMenu.Items.RemoveAt(10);
            recentMenu.IsVisible = true;
            if (save) try { File.WriteAllLines(HistoryPath, recentMenu.Items.OfType<MenuItem>().Select(m => (string)m.Tag)); } catch { }
        }

        // Reconnecting by itself, like the PC apps: while the app is open, check every 10 seconds that the headset answers,
        // and say when it goes (asleep, off the Wi-Fi) and when it's back.
        bool? lastReachable;
        bool watching;

        void StartWatching()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            timer.Tick += delegate { WatchTick(); };
            timer.Start();
            OffScreen.Resumed = WatchTick; // the phone may have slept: check straight away
        }

        async void WatchTick()
        {
            string host = Host;
            if (watching || OffScreen.Away || !settings.SetupDone || Content != main || !Ssh.IsSafeHost(host) || host.Contains("@")) return;
            watching = true;
            bool now = await Task.Run(() => Ssh.Reachable(host, 22, 2500));
            watching = false;
            bool? before = lastReachable;
            lastReachable = now;
            if (before == null || before == now || host != Host) return;
            if (!now)
            {
                SetStatus("offline (asleep?)", Ui.Red);
                Append(ReachWatch.Lost, Ui.Muted);
                return;
            }
            if (running != null) return; // a command is using the connection; leave it be
            remote.Disconnect(); // the old connection died with the headset's Wi-Fi
            if (await Work("reconnecting...", delegate { remote.Connect(host); }))
            {
                SetStatus("connected", Ui.Green);
                Append(ReachWatch.Back, Ui.Muted);
            }
        }

        // Says why a command can't start yet, instead of dropping it.
        bool Ready()
        {
            if (running == null && !busy) return true;
            Append(busy ? "Still connecting. Try again in a moment.\n" : "A command is still running. Tap Stop first, or wait.\n", Ui.Muted);
            return false;
        }

        async void RunCommand(string command)
        {
            if (!Ready()) return;
            string why = TtyDetect.Reason(command);
            if (why != null)
            {
                Append("\n$ " + command + "\n(" + why + ", so it's opening in the terminal.)\n", Ui.Muted);
                OpenTerminal(command);
                return;
            }
            string host = Host;
            if (!await Work("connecting...", delegate { remote.Connect(host); })) return;
            SetStatus("connected", Ui.Green);
            Append("\n" + host + " $ " + command + "\n", Ui.Amber);
            OffScreen.AskOnce(Dir);
            OffScreen.Running = command;
            var started = DateTime.Now;
            running = new CancellationTokenSource();
            runBtn.IsEnabled = false;
            stopBtn.IsEnabled = true;
            try
            {
                int? code = await remote.Run(command, delegate(string text, bool err) { Append(text, err ? Ui.ErrText : Ui.Text); }, running.Token);
                Append(code == null ? "[stopped watching here. It may still be running on the headset.]\n" : "[exit " + code + "]\n", Ui.Dim);
                // Like the PC apps: only a command that took a while, and only if you're in another app.
                if (code != null && OffScreen.Away && (DateTime.Now - started).TotalSeconds >= 10)
                    OffScreen.Finished(code == 0 ? "Command finished" : "Command failed (exit " + code + ")", command);
            }
            catch (Exception ex)
            {
                remote.Disconnect();
                SetStatus("can't connect", Ui.Red);
                Append(ex.Message + "\n", Ui.ErrText);
            }
            finally
            {
                running = null;
                OffScreen.Running = null;
                OffScreen.StopKeepingRunning();
                runBtn.IsEnabled = true;
                stopBtn.IsEnabled = false;
            }
        }

        // Safe from any thread. Lines queue up and land in one UI update, so a flood of output doesn't freeze the screen.
        readonly List<(string, Color)> pending = new List<(string, Color)>();

        void Append(string text, Color color)
        {
            lock (pending)
            {
                pending.Add((text, color));
                if (pending.Count > 1) return; // an update is already on its way
            }
            Dispatcher.UIThread.Post(delegate
            {
                List<(string, Color)> batch;
                lock (pending) { batch = new List<(string, Color)>(pending); pending.Clear(); }
                // Same-colour lines go in one run: fewer runs to lay out.
                for (int i = 0; i < batch.Count; )
                {
                    var sb = new System.Text.StringBuilder();
                    var c = batch[i].Item2;
                    for (; i < batch.Count && batch[i].Item2 == c; i++) sb.Append(batch[i].Item1);
                    output.Inlines.Add(new Run(sb.ToString()) { Foreground = Ui.B(c) });
                }
                // shortcut: drops the oldest output past 2000 runs; one run can hold many lines after a flood
                while (output.Inlines.Count > 2000) output.Inlines.RemoveAt(0);
                outputScroll.ScrollToEnd();
            }, DispatcherPriority.Background);
        }
    }
}
