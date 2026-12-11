// Framenal for Android: app entry points and the one screen.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
        ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.KeyboardHidden)]
    class MainActivity : AvaloniaMainActivity { }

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
                            commandsBtn = Big(new FlatButton("Commands", false)), pasteBtn = Big(new FlatButton("Paste", false)),
                            copyBtn = Big(new FlatButton("Copy", false)), clearBtn = Big(new FlatButton("Clear", false));
        static readonly string CommandsPath = Path.Combine(Dir, "commands.txt");
        readonly StackPanel quick = new StackPanel { Spacing = 8 };
        readonly TextBox listEditor = new TextBox
        {
            FontFamily = Ui.Font, FontSize = Ui.UiSize, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, IsVisible = false
        };
        readonly FlatButton editBtn = Big(new FlatButton("Edit list", false)), cancelEditBtn = Big(new FlatButton("Cancel", false));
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
            return box;
        }

        public MainView()
        {
            Background = Ui.B(Ui.Bg);
            hostBox.Text = settings.Host == "frame" ? "" : settings.Host; // "frame" is the PC apps' ssh shortcut; no shortcut here
            stopBtn.IsEnabled = false;

            connectBtn.Click += delegate { Connect(); };
            setupBtn.Click += delegate { OpenSetup(0); };
            runBtn.Click += delegate { RunTyped(); };
            stopBtn.Click += delegate { if (running != null) running.Cancel(); };
            cmdBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; RunTyped(); } };
            hostBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Connect(); } };

            editBtn.Click += delegate { if (listEditor.IsVisible) SaveList(); else EditList(); };
            cancelEditBtn.Click += delegate { ShowList(); };
            LoadQuickCommands();

            outputScroll.Content = output;
            outputScroll.Padding = new Thickness(10);
            var outputBox = new Border { BorderBrush = Ui.B(Ui.LineAccent), BorderThickness = new Thickness(1), Child = outputScroll };

            var title = Row(new StackPanel { Orientation = Orientation.Horizontal, Children = {
                Ui.Label("Framenal", Ui.Amber, true, Ui.HeadingSize), new Border { Width = 16 }, dot, status } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { setupBtn, commandsBtn } });
            var top = new StackPanel { Spacing = 10, Children = { title, Row(hostBox, connectBtn) } };
            var bottom = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0), Children = {
                Row(cmdBox, pasteBtn),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { runBtn, stopBtn, copyBtn, clearBtn } } } };

            var root = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            top.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(top);
            root.Children.Add(bottom);
            root.Children.Add(outputBox);
            // The quick commands live in a drawer on the right: swipe in from the right edge, or tap Commands.
            var paneButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { editBtn, cancelEditBtn } };
            cancelEditBtn.IsVisible = false;
            var pane = new DockPanel { Margin = new Thickness(14) };
            var paneTitle = Ui.Label("Quick commands", Ui.Amber, true, Ui.TitleSize);
            paneTitle.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(paneTitle, Dock.Top);
            DockPanel.SetDock(paneButtons, Dock.Bottom);
            paneButtons.Margin = new Thickness(0, 12, 0, 0);
            pane.Children.Add(paneTitle);
            pane.Children.Add(paneButtons);
            pane.Children.Add(new Panel { Children = { new ScrollViewer { Content = quick }, listEditor } });
            drawer.Pane = new Border { BorderBrush = Ui.B(Ui.LineAccent), BorderThickness = new Thickness(1, 0, 0, 0), Child = pane };
            drawer.Content = root;
            commandsBtn.Click += delegate { drawer.IsPaneOpen = true; };
            root.GestureRecognizers.Add(new PullGestureRecognizer(PullDirection.RightToLeft));
            root.PullGesture += delegate(object s, PullGestureEventArgs e) { if (e.Delta.X < -40) drawer.IsPaneOpen = true; };
            pasteBtn.Click += async delegate
            {
                var clip = TopLevel.GetTopLevel(this)?.Clipboard;
                var text = clip != null ? await clip.TryGetTextAsync() : null;
                if (string.IsNullOrEmpty(text)) return;
                cmdBox.Text = (cmdBox.Text ?? "") + text.TrimEnd('\n', '\r');
                cmdBox.CaretIndex = cmdBox.Text.Length;
            };
            copyBtn.Click += async delegate
            {
                var clip = TopLevel.GetTopLevel(this)?.Clipboard;
                string text = string.IsNullOrEmpty(output.SelectedText) ? output.Inlines.Text : output.SelectedText;
                if (clip == null || string.IsNullOrEmpty(text)) return;
                await clip.SetTextAsync(text);
                Append(string.IsNullOrEmpty(output.SelectedText) ? "\n[copied all output]\n" : "\n[copied the selection]\n", Ui.Dim);
            };
            clearBtn.Click += delegate { output.Inlines.Clear(); };
            main = drawer;
            Content = drawer;

            Append("Framenal " + AppVersion.Current + " - runs commands on your Steam Frame over SSH.\n" +
                   "Put the phone on the same Wi-Fi as the headset, type the headset's IP address and tap Connect.\n" +
                   "(On the headset: Settings > Developer, with Developer Mode on.)\n", Ui.Muted);
            if (!settings.SetupDone) OpenSetup(0);
            else if (hostBox.Text.Length > 0) Connect();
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
                    drawer.IsPaneOpen = false;
                    RunCommand(item.Command);
                };
                quick.Children.Add(b);
            }
        }

        void EditList()
        {
            try { listEditor.Text = File.ReadAllText(CommandsPath); } catch { listEditor.Text = QuickCommands.DefaultFileText(); }
            listEditor.IsVisible = cancelEditBtn.IsVisible = true;
            editBtn.Text = "Save";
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
            listEditor.IsVisible = cancelEditBtn.IsVisible = false;
            editBtn.Text = "Edit list";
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
            if (command.Length == 0) return;
            cmdBox.Text = "";
            RunCommand(command);
        }

        async void RunCommand(string command)
        {
            if (running != null) return;
            string why = TtyDetect.Reason(command);
            if (why != null)
            {
                Append("\n$ " + command + "\nThat one needs a real terminal (" + why + "), which the Android app doesn't have yet. Run it from the PC app.\n", Ui.ErrText);
                return;
            }
            string host = Host;
            if (!await Work("connecting...", delegate { remote.Connect(host); })) return;
            SetStatus("connected", Ui.Green);
            Append("\n" + host + " $ " + command + "\n", Ui.Amber);
            running = new CancellationTokenSource();
            runBtn.IsEnabled = false;
            stopBtn.IsEnabled = true;
            try
            {
                int? code = await remote.Run(command, delegate(string text, bool err) { Append(text, err ? Ui.ErrText : Ui.Text); }, running.Token);
                Append(code == null ? "[stopped watching here. It may still be running on the headset.]\n" : "[exit " + code + "]\n", Ui.Dim);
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
                runBtn.IsEnabled = true;
                stopBtn.IsEnabled = false;
            }
        }

        // Safe from any thread.
        void Append(string text, Color color)
        {
            Dispatcher.UIThread.Post(delegate
            {
                output.Inlines.Add(new Run(text) { Foreground = Ui.B(color) });
                // shortcut: drops the oldest output past 2000 runs; the PC apps trim by characters, which matters only for huge logs
                while (output.Inlines.Count > 2000) output.Inlines.RemoveAt(0);
                outputScroll.ScrollToEnd();
            });
        }
    }
}
