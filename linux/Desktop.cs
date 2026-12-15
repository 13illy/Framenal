// Linux desktop plumbing: opening terminal windows, files and links, desktop notifications, and a yes/no dialog.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Framenal
{
    static class Terminal
    {
        // How each terminal takes a program to run. "--" style and "-e" style take the program and its
        // arguments as separate words; "-x string" style takes one shell-quoted string.
        class Emulator
        {
            public string Name;
            public string[] Before;
            public bool OneString;
            public Emulator(string name, bool oneString, params string[] before) { Name = name; OneString = oneString; Before = before; }
        }

        static readonly Emulator[] Known =
        {
            new Emulator("konsole", false, "-e"),
            new Emulator("gnome-terminal", false, "--"),
            new Emulator("ptyxis", true, "--new-window", "-x"),
            new Emulator("kgx", false, "--"),
            new Emulator("xfce4-terminal", false, "-x"),
            new Emulator("mate-terminal", false, "-x"),
            new Emulator("qterminal", false, "-e"),
            new Emulator("lxterminal", true, "-e"),
            new Emulator("tilix", true, "-e"),
            new Emulator("terminator", false, "-x"),
            new Emulator("alacritty", false, "-e"),
            new Emulator("kitty", false),
            new Emulator("foot", false),
            new Emulator("wezterm", false, "start", "--"),
            new Emulator("ghostty", false, "-e"),
            new Emulator("xterm", false, "-e"),
            new Emulator("x-terminal-emulator", false, "-e"),
        };

        // The desktop's own terminal first, then whatever else is installed.
        static IEnumerable<Emulator> Candidates()
        {
            var term = Environment.GetEnvironmentVariable("TERMINAL");
            if (!string.IsNullOrEmpty(term) && !term.Contains(" ")) yield return new Emulator(term, false, "-e");
            var desktop = (Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").ToUpperInvariant();
            string preferred = desktop.Contains("KDE") ? "konsole"
                : desktop.Contains("GNOME") ? "gnome-terminal"
                : desktop.Contains("XFCE") ? "xfce4-terminal"
                : desktop.Contains("MATE") ? "mate-terminal"
                : desktop.Contains("LXQT") ? "qterminal" : null;
            foreach (var e in Known) if (e.Name == preferred) yield return e;
            if (preferred == "gnome-terminal")
            {
                // Newer GNOME ships Console (kgx) or Ptyxis instead of GNOME Terminal.
                foreach (var e in Known) if (e.Name == "ptyxis" || e.Name == "kgx") yield return e;
            }
            foreach (var e in Known) if (e.Name != preferred) yield return e;
        }

        public static string ShellQuote(string s)
        {
            return "'" + s.Replace("'", "'\\''") + "'";
        }

        public static string Join(IEnumerable<string> argv)
        {
            var sb = new StringBuilder();
            foreach (var a in argv) { if (sb.Length > 0) sb.Append(' '); sb.Append(ShellQuote(a)); }
            return sb.ToString();
        }

        // Opens a terminal window running argv. Returns null, or why it couldn't.
        public static string Open(IList<string> argv)
        {
            foreach (var e in Candidates())
            {
                var path = e.Name.Contains("/") ? e.Name : Os.FindOnPath(e.Name);
                if (path == null) continue;
                try
                {
                    var psi = new ProcessStartInfo(path) { UseShellExecute = false };
                    foreach (var a in e.Before) psi.ArgumentList.Add(a);
                    if (e.OneString) psi.ArgumentList.Add(Join(argv));
                    else foreach (var a in argv) psi.ArgumentList.Add(a);
                    using (Process.Start(psi)) { }
                    return null;
                }
                catch { }
            }
            return L.T("Couldn't find a terminal program to open. Install one (for example konsole, gnome-terminal or xterm), " +
                   "or set the TERMINAL environment variable. You can also run this in a terminal yourself:") + "\n  " + Join(argv);
        }
    }

    static class Shell
    {
        // Opens a file or link with the desktop's default app. Returns null, or why it couldn't.
        public static string Open(string target)
        {
            foreach (var opener in new[] { "xdg-open", "gio", "kde-open", "gnome-open" })
            {
                var path = Os.FindOnPath(opener);
                if (path == null) continue;
                try
                {
                    var psi = new ProcessStartInfo(path) { UseShellExecute = false };
                    if (opener == "gio") psi.ArgumentList.Add("open");
                    psi.ArgumentList.Add(target);
                    using (Process.Start(psi)) { }
                    return null;
                }
                catch { }
            }
            return L.F("Couldn't open {0} (xdg-open isn't installed).", target);
        }

        // A desktop notification, if notify-send is installed. Quietly does nothing otherwise.
        public static void Notify(string title, string body, bool warning)
        {
            var path = Os.FindOnPath("notify-send");
            if (path == null) return;
            try
            {
                var psi = new ProcessStartInfo(path) { UseShellExecute = false };
                psi.ArgumentList.Add("--app-name=Framenal");
                psi.ArgumentList.Add("--icon=framenal");
                if (warning) psi.ArgumentList.Add("--urgency=critical");
                psi.ArgumentList.Add(title);
                psi.ArgumentList.Add(body);
                using (Process.Start(psi)) { }
            }
            catch { }
        }
    }

    static class Dialog
    {
        // A themed yes/no question. "No" is the default, like the Windows app.
        public static Task<bool> Confirm(Window owner, string question)
        {
            var w = new Window
            {
                Title = "Framenal",
                Icon = owner.Icon,
                Width = 520,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Ui.B(Ui.Bg),
                ShowInTaskbar = false,
                FlowDirection = L.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            };
            var text = new TextBlock
            {
                Text = question,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Ui.B(Ui.Text),
                FontFamily = Ui.Font,
                FontSize = Ui.UiSize,
                Margin = new Thickness(22, 22, 22, 18),
            };
            var yes = new FlatButton(L.T("Yes"), false) { Width = 90 };
            var no = new FlatButton(L.T("NO"), true) { Width = 90 };
            bool answer = false;
            yes.Click += delegate { answer = true; w.Close(); };
            no.Click += delegate { w.Close(); };
            // A focused FlatButton handles its own Enter/Space first (and marks it handled), so Enter here only means No when no button has focus.
            w.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape || e.Key == Key.Enter || e.Key == Key.N) { w.Close(); e.Handled = true; }
                else if (e.Key == Key.Y) { answer = true; w.Close(); e.Handled = true; }
            };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Margin = new Thickness(22, 0, 22, 20),
                Children = { yes, no },
            };
            var root = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(text);
            w.Content = root;
            return w.ShowDialog(owner).ContinueWith(t => answer, TaskScheduler.FromCurrentSynchronizationContext());
        }
    }
}
