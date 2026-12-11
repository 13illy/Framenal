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
        const double Touch = 44; // Android's minimum comfortable touch height, in dp

        static readonly string Dir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        static readonly string SettingsPath = Path.Combine(Dir, "settings.txt");

        readonly Remote remote = new Remote(Dir);
        readonly Settings settings = Settings.Load(SettingsPath);
        readonly TextBox hostBox = Ui.MakeInput(Ui.CmdSize), cmdBox = Ui.MakeInput(Ui.CmdSize), passBox = Ui.MakeInput(Ui.CmdSize);
        readonly SelectableTextBlock output = new SelectableTextBlock
        {
            FontFamily = Ui.Font, FontSize = Ui.MonoSize, Foreground = Ui.B(Ui.Text), TextWrapping = TextWrapping.Wrap
        };
        readonly ScrollViewer outputScroll = new ScrollViewer();
        readonly Dot dot = new Dot { Margin = new Thickness(0, 0, 8, 0) };
        readonly TextBlock status = Ui.Label("not connected", Ui.Muted);
        readonly FlatButton connectBtn = Big(new FlatButton("CONNECT", true)), runBtn = Big(new FlatButton("RUN", true)),
                            stopBtn = Big(new FlatButton("Stop", false)), pairBtn = Big(new FlatButton("PAIR", true));
        readonly StackPanel pairRow = new StackPanel { Spacing = 8, IsVisible = false };
        readonly WrapPanel quick = new WrapPanel();
        CancellationTokenSource running;
        bool busy;

        static FlatButton Big(FlatButton b) { b.Height = Touch; return b; }

        public MainView()
        {
            Background = Ui.B(Ui.Bg);
            foreach (var box in new[] { hostBox, cmdBox, passBox }) box.Height = box.MinHeight = Touch;
            hostBox.PlaceholderText = "Headset IP address, e.g. 192.168.1.50";
            hostBox.Text = settings.Host == "frame" ? "" : settings.Host; // "frame" is the PC apps' ssh shortcut; no shortcut here
            cmdBox.PlaceholderText = "Type a command";
            passBox.PlaceholderText = "Headset password";
            passBox.PasswordChar = '•';
            stopBtn.IsEnabled = false;

            connectBtn.Click += delegate { Connect(); };
            pairBtn.Click += delegate { Pair(); };
            runBtn.Click += delegate { RunTyped(); };
            stopBtn.Click += delegate { if (running != null) running.Cancel(); };
            cmdBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; RunTyped(); } };
            hostBox.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; Connect(); } };

            foreach (var raw in QuickCommands.Default.Split('\n'))
            {
                var qc = QuickCommands.Parse(raw);
                if (qc == null || qc.InWindow) continue; // shortcut: no terminal window on Android, so > commands are left out until there's a built-in terminal
                var b = Big(new FlatButton(qc.Label, false) { Margin = new Thickness(0, 0, 8, 8) });
                b.Click += delegate { RunCommand(qc.Command); };
                quick.Children.Add(b);
            }

            pairRow.Children.Add(Ui.Label("The headset doesn't know this phone yet. Type the password you set on the headset " +
                "(Settings > Developer > Set User Password). It's used once to add this phone's key, and never stored.", Ui.Amber));
            ((TextBlock)pairRow.Children[0]).TextWrapping = TextWrapping.Wrap;
            pairRow.Children.Add(Row(passBox, pairBtn));

            outputScroll.Content = output;
            outputScroll.Padding = new Thickness(10);
            var outputBox = new Border { BorderBrush = Ui.B(Ui.LineAccent), BorderThickness = new Thickness(1), Child = outputScroll };

            var title = new StackPanel { Orientation = Orientation.Horizontal, Children = {
                Ui.Label("Framenal", Ui.Amber, true, Ui.HeadingSize), new Border { Width = 16 }, dot, status } };
            var top = new StackPanel { Spacing = 10, Children = { title, Row(hostBox, connectBtn), pairRow,
                new ScrollViewer { Content = quick, MaxHeight = 2 * (Touch + 8) } } };
            var bottom = Row(cmdBox, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { runBtn, stopBtn } });
            bottom.Margin = new Thickness(0, 10, 0, 0);

            var root = new DockPanel { Margin = new Thickness(14) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            top.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(top);
            root.Children.Add(bottom);
            root.Children.Add(outputBox);
            Content = root;

            Append("Framenal " + AppVersion.Current + " - runs commands on your Steam Frame over SSH.\n" +
                   "Put the phone on the same Wi-Fi as the headset, type the headset's IP address and tap Connect.\n" +
                   "(On the headset: Settings > Developer, with Developer Mode on.)\n", Ui.Muted);
            if (hostBox.Text.Length > 0) Connect();
        }

        static DockPanel Row(Control fill, Control right)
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
                pairRow.IsVisible = true;
                passBox.Focus();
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
                pairRow.IsVisible = false;
                RunCommand(SshRun.TestCommand);
            }
        }

        async void Pair()
        {
            string host = Host, password = passBox.Text ?? "";
            if (password.Length == 0) return;
            passBox.Text = "";
            if (await Work("pairing...", delegate { remote.InstallKey(host, password); }))
            {
                Append("This phone is paired: it logs in to the headset without a password now.\n", Ui.Green);
                pairRow.IsVisible = false;
                Connect();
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
