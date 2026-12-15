// Framenal settings (the Settings button, top right), like the Android app's: your headsets (switch, rename, forget,
// add one), privacy, updates and language. Each change is saved straight away.
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Framenal
{
    partial class MainWindow
    {
        async void OpenSettings()
        {
            string switchTo = null;
            bool addOne = false;
            var w = new Window
            {
                Title = L.T("Settings"), Icon = Icon, Width = 600, Height = 640, CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Ui.B(Ui.Bg), ShowInTaskbar = false,
                FontFamily = Ui.Font, FontSize = Ui.UiSize,
                FlowDirection = L.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            };
            w.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Escape) { w.Close(); e.Handled = true; } };

            var page = new StackPanel { Margin = new Thickness(24, 4, 24, 16) };
            page.Children.Add(SetGroup("Headsets"));
            var heads = new StackPanel();
            page.Children.Add(heads);
            Action fill = null;
            fill = delegate
            {
                heads.Children.Clear();
                string current;
                int port;
                Ssh.ResolveTarget(Host(), out current, out port);
                var list = Headsets.Load(headsetsFile);
                if (list.Count == 0) heads.Children.Add(SetNote("No headsets yet. Each Frame that connects is added here."));
                foreach (var h in list)
                {
                    string address = h[0];
                    heads.Children.Add(HeadsetRow(h[1] == address ? "" : h[1], address, address == current,
                        delegate { switchTo = address; w.Close(); },
                        delegate { Headsets.Forget(headsetsFile, address); fill(); pickBtn.IsVisible = Headsets.Load(headsetsFile).Count > 0; }));
                }
                var add = new FlatButton(L.T("+ Add another headset"), false) { Margin = new Thickness(0, 12, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
                add.Click += delegate { addOne = true; w.Close(); };
                heads.Children.Add(add);
            };
            fill();

            page.Children.Add(SetGroup("Privacy"));
            page.Children.Add(SwitchRow("Hide IP addresses", "IP addresses show as ███ in the output and the HOST box, for screen recording. Ctrl+C still copies the real text.",
                settings.HideIps, delegate(bool v) { settings.HideIps = v; PrivacyChanged(); fill(); }));
            page.Children.Add(SwitchRow("Hide secrets (passwords, tokens, keys)", "password=…, token=… and api_key=… in the output show as ███.",
                settings.HideSecrets, delegate(bool v) { settings.HideSecrets = v; PrivacyChanged(); }));

            page.Children.Add(SetGroup("Updates"));
            page.Children.Add(SwitchRow("Check for updates when Framenal opens", "Looks for a newer version on GitHub. Clicking the version number checks any time.",
                settings.AutoUpdateCheck, delegate(bool v) { settings.AutoUpdateCheck = v; SaveSettings(); }));

            page.Children.Add(SetGroup("Language"));
            var lang = new FlatButton(L.CurrentName + "  ▾", false) { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4) };
            lang.Click += delegate { LanguageMenu(lang); };
            page.Children.Add(lang);
            page.Children.Add(SetNote("Framenal restarts in the language you pick."));

            var done = new FlatButton(L.T("Done"), true);
            done.Click += delegate { w.Close(); };
            var nav = new DockPanel { Height = 64, Margin = new Thickness(24, 0) };
            DockPanel.SetDock(done, Dock.Right);
            nav.Children.Add(done);
            nav.Children.Add(Ui.Label("Framenal " + AppVersion.Current, Ui.Dim));
            var root = new DockPanel();
            DockPanel.SetDock(nav, Dock.Bottom);
            root.Children.Add(nav);
            root.Children.Add(Ui.Rule(Ui.Line, Dock.Bottom));
            root.Children.Add(new ScrollViewer { Content = page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
            w.Content = root;

            await w.ShowDialog(this);
            if (switchTo != null) SwitchHeadset(switchTo);
            else if (addOne) OpenSetup();
        }

        static TextBlock SetGroup(string name)
        {
            var g = Ui.Label(L.T(name).ToUpperInvariant(), Ui.Amber, true);
            g.Margin = new Thickness(0, 22, 0, 6);
            return g;
        }

        static TextBlock SetNote(string text)
        {
            var n = Ui.Label(L.T(text), Ui.Muted);
            n.TextWrapping = TextWrapping.Wrap;
            n.Margin = new Thickness(0, 6, 0, 0);
            return n;
        }

        static Border Underlined(Control c)
        {
            return new Border { BorderBrush = Ui.B(Ui.Line), BorderThickness = new Thickness(0, 0, 0, 1), Child = c };
        }

        // A setting as a row: its name, a line under it, and a square switch on the right. Click anywhere on the row.
        static Control SwitchRow(string title, string sub, bool on, Action<bool> set)
        {
            var sw = new SquareSwitch(L.T(title), on) { Margin = new Thickness(20, 0, 0, 0) };
            sw.IsCheckedChanged += delegate { set(sw.IsChecked == true); };
            var subText = Ui.Label(L.T(sub), Ui.Muted);
            subText.TextWrapping = TextWrapping.Wrap;
            var text = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { Ui.Label(L.T(title), Ui.Text, true), subText } };
            var row = new DockPanel { MinHeight = 64, Margin = new Thickness(0, 6), Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
            DockPanel.SetDock(sw, Dock.Right);
            row.Children.Add(sw);
            row.Children.Add(text);
            row.PointerEntered += delegate { sw.Hover = true; };
            row.PointerExited += delegate { sw.Hover = false; };
            row.PointerReleased += delegate(object s, PointerReleasedEventArgs e)
            {
                if (e.Source is SquareSwitch || !new Rect(row.Bounds.Size).Contains(e.GetPosition(row))) return; // the switch toggles itself
                sw.IsChecked = sw.IsChecked != true;
            };
            return Underlined(row);
        }

        // One remembered headset: its name (type to rename it), its address, and Use / Forget.
        Control HeadsetRow(string name, string address, bool current, Action use, Action forget)
        {
            var box = Ui.MakeInput(Ui.UiSize);
            box.Width = 190;
            box.Text = name;
            box.Watermark = L.T("Name");
            box.FlowDirection = FlowDirection.LeftToRight;
            ToolTip.SetTip(box, L.T("Its name in your list. Type to rename it."));
            box.LostFocus += delegate { Headsets.Rename(headsetsFile, address, box.Text); };
            box.KeyDown += delegate(object s, KeyEventArgs e) { if (e.Key == Key.Enter) { Headsets.Rename(headsetsFile, address, box.Text); e.Handled = true; } };

            var forgetBtn = new FlatButton(L.T("Forget"), false) { Margin = new Thickness(8, 0, 0, 0) };
            forgetBtn.Click += delegate { forget(); };
            Control useCtl;
            if (current) useCtl = Ui.Label(L.T("In use"), Ui.Green, true);
            else
            {
                var b = new FlatButton(L.T("Use"), true);
                b.Click += delegate { use(); };
                ToolTip.SetTip(b, L.T("Switch to this headset."));
                useCtl = b;
            }
            var addr = Ui.Label(Privacy.Mask(address, settings.HideIps, false), Ui.Muted);
            addr.Margin = new Thickness(12, 0);
            addr.TextTrimming = TextTrimming.CharacterEllipsis;
            addr.FlowDirection = FlowDirection.LeftToRight;
            var row = new DockPanel { Height = 56 };
            foreach (var c in new Control[] { forgetBtn, useCtl }) { DockPanel.SetDock(c, Dock.Right); c.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(c); }
            DockPanel.SetDock(box, Dock.Left);
            row.Children.Add(box);
            row.Children.Add(addr);
            return Underlined(row);
        }

        // After Hide IP addresses or Hide secrets changes (the Hide button or Settings).
        void PrivacyChanged()
        {
            SaveSettings();
            Remask(0);
            MaskHost();
            privacyBtn.Text = settings.HideIps || settings.HideSecrets ? L.T("Hidden") : L.T("Hide");
        }

        // Picking a language saves it and restarts Framenal in it.
        void LanguageMenu(Control anchor)
        {
            var menu = new MenuFlyout();
            for (int i = -1; i < L.Codes.Length; i++)
            {
                string code = i < 0 ? "" : L.Codes[i];
                var item = new MenuItem { Header = (code == settings.Language ? "✓  " : "     ") + (i < 0 ? L.T("Same as the system") : L.Names[i]) };
                item.Click += delegate
                {
                    if (code == settings.Language) return;
                    settings.Language = code;
                    SaveSettings();
                    try { System.Diagnostics.Process.Start(Environment.ProcessPath); Close(); } catch { }
                };
                menu.Items.Add(item);
            }
            menu.ShowAt(anchor);
        }
    }
}
