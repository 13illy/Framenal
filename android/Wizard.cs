// Framenal for Android: the first-run setup wizard, the phone version of the PC apps' wizard
// (no "set up this computer" step: the app makes its own key and needs no ssh settings).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Renci.SshNet.Common;

namespace Framenal
{
    class Wizard : UserControl
    {
        static readonly string[] StepNames = { "Welcome", "Developer Mode", "Find the headset", "Pair this phone", "Done" };
        public const string DevGuide = "https://partner.steamgames.com/doc/steamhardware/steamframe/setup";

        readonly Remote remote;
        readonly Action<string> finished; // called with the host, or null if the user closed setup
        readonly StackPanel content = new StackPanel { Spacing = 12 };
        readonly TextBlock stepLabel = Ui.Label("", Ui.Muted);
        readonly FlatButton back = MainView.Big(new FlatButton(L.T("Back"), false)), next = MainView.Big(new FlatButton(L.T("NEXT"), true));
        const double TextSize = 16; // phone-readable body text
        readonly UniformGrid progress = new UniformGrid { Rows = 1, Height = 4 };
        int step, seq; // seq: bumped on every step change, so late network replies for an old step are dropped
        string host;
        bool devModeDone, found, paired;

        public Wizard(Remote remote, string host, int startStep, Action<string> finished)
        {
            this.remote = remote;
            this.host = host.Length > 0 ? host : "frame.local";
            this.finished = finished;
            Background = Ui.B(Ui.Bg);
            if (L.Rtl) FlowDirection = FlowDirection.RightToLeft;

            back.Click += delegate { if (step == 0) finished(null); else Go(step - 1); };
            next.Click += delegate { if (step == StepNames.Length - 1) finished(this.host); else Go(step + 1); };
            // Phone layout: two big buttons sharing the bottom row, NEXT on the right under the thumb.
            var nav = new Grid { ColumnDefinitions = new ColumnDefinitions("*,2*"), ColumnSpacing = 10, Margin = new Thickness(0, 12, 0, 0) };
            foreach (var b in new[] { back, next }) { b.Width = double.NaN; b.Height = 52; b.HorizontalAlignment = HorizontalAlignment.Stretch; }
            Grid.SetColumn(next, 1);
            nav.Children.Add(back);
            nav.Children.Add(next);

            var root = new DockPanel { Margin = new Thickness(16, 12), MaxWidth = 720 }; // readable line length on tablets and landscape
            stepLabel.FontSize = TextSize - 2;
            var top = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 0, 14),
                Children = { Ui.Label(L.F("{0} setup", MainView.AppName), Ui.Amber, true, 22), progress, stepLabel } };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(nav, Dock.Bottom);
            root.Children.Add(top);
            root.Children.Add(nav);
            root.Children.Add(new ScrollViewer { Content = content });
            Content = root;
            Go(startStep);
        }

        void Go(int s)
        {
            step = s;
            seq++;
            content.Children.Clear();
            stepLabel.Text = L.F("Step {0} of {1}: {2}", s + 1, StepNames.Length, L.T(StepNames[s]));
            progress.Children.Clear();
            for (int i = 0; i < StepNames.Length; i++)
                progress.Children.Add(new Border { Background = Ui.B(i <= s ? Ui.Amber : Ui.Line), Margin = new Thickness(0, 0, i < StepNames.Length - 1 ? 4 : 0, 0) });
            back.Text = L.T(s == 0 ? "Close" : "Back");
            next.Text = L.T(s == 0 ? "START" : s == StepNames.Length - 1 ? "FINISH" : "NEXT");
            if (s == 0) BuildWelcome();
            if (s == 1) BuildDevMode();
            if (s == 2) BuildFind();
            if (s == 3) BuildPair();
            if (s == 4) Para(L.F("All set. This phone logs in to the headset at {0} without a password.\n\n" +
                             "Tap a quick command or type your own. You can run setup again from the Setup button.", host), Ui.Text);
            UpdateNav();
        }

        void UpdateNav()
        {
            next.IsEnabled = step == 1 ? devModeDone : step == 2 ? found : step == 3 ? paired : true;
        }

        TextBlock Para(string text, Color color)
        {
            var t = Ui.Label(L.T(text), color, false, TextSize); // Para and Set translate their text
            t.TextWrapping = TextWrapping.Wrap;
            t.LineHeight = TextSize * 1.4;
            content.Children.Add(t);
            return t;
        }

        static void Set(TextBlock t, Color color, string text)
        {
            t.Text = L.T(text);
            t.Foreground = Ui.B(color);
            t.IsVisible = true;
        }

        // Runs network work off the UI thread; done runs on the UI thread unless the step changed meanwhile.
        void OffThread<T>(Func<T> work, Action<T, Exception> done)
        {
            int mine = seq;
            Task.Run(delegate
            {
                T result = default(T);
                Exception error = null;
                try { result = work(); } catch (Exception ex) { error = ex; }
                Dispatcher.UIThread.Post(delegate { if (mine == seq) done(result, error); });
            });
        }

        void BuildWelcome()
        {
            Para("Framenal sends commands to your Steam Frame's Linux terminal over SSH, a secure remote login. " +
                 "This connects this phone to the headset. It takes a couple of minutes:", Ui.Text);
            Para("1. Turn on Developer Mode on the headset\n2. Find the headset on your Wi-Fi\n3. Pair this phone with the headset password",
                 Ui.Muted);
        }

        void BuildDevMode()
        {
            Para("On the headset, do this once:", Ui.Text);
            Para("1. Open Steam Settings (the cog) > System.\n\n" +
                 "2. Turn on Enable Developer Mode. This allows SSH, adb and remote desktop.", Ui.Text);
            Para("3. In the list on the left, scroll down to Developer. On that page, choose Set User Password.\n\n" +
                 "4. Pick a password and remember it. You'll type it once in a later step.", Ui.Text);
            var link = Para("Show me how (Valve's guide, with pictures)", Ui.Amber);
            link.TextDecorations = TextDecorations.Underline;
            link.PointerReleased += delegate { var l = TopLevel.GetTopLevel(this); if (l != null) l.Launcher.LaunchUriAsync(new Uri(DevGuide)); };
            var cb = new CheckBox { Content = new TextBlock { Text = L.T("I've turned on Developer Mode and set a password"), TextWrapping = TextWrapping.Wrap,
                                                              FontSize = TextSize, Foreground = Ui.B(Ui.Text) },
                                    IsChecked = devModeDone, MinHeight = MainView.Touch };
            cb.IsCheckedChanged += delegate { devModeDone = cb.IsChecked == true; UpdateNav(); };
            content.Children.Add(cb);
        }

        void BuildFind()
        {
            Para("Make sure the headset is on and on the same Wi-Fi as this phone. Its network name is \"frame\" " +
                 "unless you changed it in Steam Settings > System > Hostname.", Ui.Text);
            var box = MainView.Input("Name or IP address");
            box.Text = host;
            var search = MainView.Big(new FlatButton(L.T("Search"), false));
            content.Children.Add(MainView.Row(box, search));
            var s1 = Para("", Ui.Muted);
            var picks = new StackPanel { Spacing = 8 };
            content.Children.Add(picks);
            var hint = Para("", Ui.Muted);
            Action go = delegate
            {
                string input = (box.Text ?? "").Trim();
                found = false;
                UpdateNav();
                hint.IsVisible = false;
                picks.Children.Clear();
                seq++; // a newer search (or a bad address) wins over an older search still running
                if (!Ssh.IsSafeHost(input) || input.Contains("@"))
                {
                    Set(s1, Ui.ErrText, L.F("\"{0}\" doesn't look like a host name or IP address, like frame.local or 192.168.1.50.", input));
                    return;
                }
                Set(s1, Ui.Amber, L.F("Looking for {0} ...", input));
                bool everyFrame = input.Equals("frame", StringComparison.OrdinalIgnoreCase) || input.Equals("frame.local", StringComparison.OrdinalIgnoreCase);
                // One headset found by name: that's it. More than one, or anything the sweep found (it may be a router or a
                // computer, not a Frame): a button for each.
                Func<List<FindResult>, bool, bool> pick = (all, fromSweep) =>
                {
                    if (all == null || all.Count == 0) return false;
                    if (all.Count == 1 && !fromSweep)
                    {
                        Set(s1, Ui.Green, L.F("Found {0}. SSH is answering.", Where(all[0])));
                        host = all[0].Ip;
                        found = true;
                        UpdateNav();
                        return true;
                    }
                    Set(s1, Ui.Text, fromSweep ? L.T("These devices on this phone's networks answer SSH. Tap the headset to set it up:")
                                           : L.F("Found {0} headsets. Tap the one to set up:", all.Count));
                    foreach (var f in all)
                    {
                        var r = f;
                        var b = MainView.Big(new FlatButton(r.Name == r.Ip ? r.Ip : r.Name + "   " + r.Ip, false));
                        b.HorizontalAlignment = HorizontalAlignment.Stretch;
                        b.Click += delegate
                        {
                            foreach (var other in picks.Children) other.Opacity = 0.5;
                            b.Opacity = 1;
                            Set(s1, Ui.Green, L.F("Setting up {0}.", Where(r)));
                            host = r.Ip;
                            found = true;
                            UpdateNav();
                        };
                        picks.Children.Add(b);
                    }
                    return true;
                };
                OffThread(() => everyFrame ? FindFrames() : new List<FindResult>(), (all, error1) =>
                {
                if (pick(all, false)) return;
                OffThread(() => remote.Find(Ssh.SearchNames(input)), (r, error) =>
                {
                    if (r == null || r.Ip == null || !r.PortOpen)
                    {
                        // Not by name, or the name gives an address where SSH doesn't answer: on this phone's hotspot names
                        // don't resolve, or resolve to the headset's old address on another Wi-Fi. Every address there answering SSH.
                        Set(s1, Ui.Amber, "Searching this phone's networks, including its hotspot...");
                        OffThread(() => remote.Sweep().Cast<FindResult>().ToList(), (swept, error2) =>
                        {
                            if (pick(swept, true)) return;
                            if (r != null && r.Ip != null)
                            {
                                Set(s1, Ui.ErrText, L.F("Found {0}, but it isn't accepting SSH connections.", Where(r)));
                                Set(hint, Ui.Muted, "Check Developer Mode is on (previous step), then tap Search again.");
                                return;
                            }
                            Set(s1, Ui.ErrText, L.F("Couldn't find \"{0}\" on the network.", input));
                            Set(hint, Ui.Muted, L.T("Check the headset is awake and on the same Wi-Fi as this phone, or on this phone's hotspot, then tap Search. " +
                                "If it still isn't found, type its IP address instead: it's in the headset's Wi-Fi settings, or your router's or hotspot's list of devices."));
                        });
                    }
                    else
                    {
                        Set(s1, Ui.Green, L.F("Found {0}. SSH is answering.", Where(r)));
                        host = r.Ip; // the IP, since a phone may not resolve the name again later (e.g. .local on older Android)
                        found = true;
                        UpdateNav();
                    }
                });
                });
            };
            box.TextChanged += delegate { if (found) { found = false; UpdateNav(); } }; // the found address no longer matches the box
            search.Click += delegate { go(); };
            box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; go(); } };
            go();
        }

        // Two Frames on one Wi-Fi can't both be "frame": the second answers as frame-2, and so on. Ask for all of them at once.
        static string Where(FindResult r) { return r.Name == r.Ip ? L.F("the headset at {0}", r.Ip) : L.F("{0} at {1}", r.Name, r.Ip); }

        List<FindResult> FindFrames()
        {
            var names = new[] { "frame", "frame-2", "frame-3", "frame-4", "frame-5" };
            var tasks = names.Select(n => Task.Run(() => remote.Find(new List<string> { n, n + ".local" }))).ToArray();
            // "frame" as long as it takes (like the old search); the others get 1.5 s more, since a name nobody has waits out
            // its lookup timeout.
            try { tasks[0].Wait(); } catch (AggregateException) { }
            try { Task.WaitAll(tasks, 1500); } catch (AggregateException) { }
            return tasks.Where(t => t.Status == TaskStatus.RanToCompletion).Select(t => t.Result).Where(r => r.Ip != null && r.PortOpen)
                        .GroupBy(r => r.Ip).Select(g => g.First()).ToList();
        }

        void BuildPair()
        {
            var st = Para("Checking whether this phone can already log in...", Ui.Amber);
            var info = Para("Type the headset password you set in step 2 and tap Pair. It's used once to add this phone's own key " +
                            "to the headset, and it's never stored. After that, the phone logs in with the key.", Ui.Text);
            var pass = MainView.Input("Headset password");
            MainView.Secret(pass, true, !Prefs.ShowPasswords);
            var pair = MainView.Big(new FlatButton(L.T("PAIR"), true));
            var row = MainView.Row(pass, pair);
            content.Children.Add(row);
            var result = Para("", Ui.Muted);
            info.IsVisible = row.IsVisible = result.IsVisible = false;

            OffThread(() => { remote.Connect(host); return true; }, (ok, error) =>
            {
                if (error == null) { Set(st, Ui.Green, "Already paired: this phone logs in to the headset without a password."); paired = true; UpdateNav(); return; }
                st.IsVisible = false;
                info.IsVisible = row.IsVisible = true;
                pass.Focus();
            });

            Action go = delegate
            {
                string password = pass.Text ?? "";
                if (password.Length == 0) return;
                pass.Text = "";
                pair.IsEnabled = false;
                Set(result, Ui.Amber, "Pairing...");
                OffThread(() => { remote.InstallKey(host, password); remote.Connect(host); return true; }, (ok, error) =>
                {
                    pair.IsEnabled = true;
                    if (error == null) { Set(result, Ui.Green, "Done: this phone now logs in without a password."); paired = true; UpdateNav(); }
                    else if (error is SshAuthenticationException) Set(result, Ui.ErrText, "The headset said the password is wrong. Check it on the headset (Developer > Set User Password) and try again.");
                    else Set(result, Ui.ErrText, L.F("That didn't work: {0}", error.Message));
                });
            };
            pair.Click += delegate { go(); };
            pass.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; go(); } };
        }
    }
}
