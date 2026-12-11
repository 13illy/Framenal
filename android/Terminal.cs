// Framenal for Android: a real terminal (pty over SSH), for sudo, top and anything else that asks questions.
// XtermSharp does the xterm emulation; this file draws its screen and turns the phone keyboard into key presses.
using System;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Renci.SshNet;
using XtermSharp;
using Color = Avalonia.Media.Color;

namespace Framenal
{
    class TerminalScreen : UserControl
    {
        const string Sentinel = "  "; // the input box always holds this, so a backspace on an "empty" box is still seen
        readonly Remote remote;
        readonly string host, command;
        readonly Action closed;
        readonly TerminalView view = new TerminalView();
        readonly TextBox input = MainView.Input("Type here (sent as you type)");
        readonly FlatButton ctrlBtn;
        ShellStream shell;
        bool ctrl, resetting;

        public TerminalScreen(Remote remote, string host, string command, Action closed)
        {
            this.remote = remote;
            this.host = host;
            this.command = command;
            this.closed = closed;
            Background = Ui.B(Ui.Bg);

            input.Text = Sentinel;
            input.TextChanged += delegate { OnTyped(); };
            input.AddHandler(KeyDownEvent, delegate(object s, KeyEventArgs e)
            {
                string seq = e.Key == Key.Enter ? "\r" : e.Key == Key.Up ? Arrow('A') : e.Key == Key.Down ? Arrow('B')
                           : e.Key == Key.Right ? Arrow('C') : e.Key == Key.Left ? Arrow('D') : e.Key == Key.Tab ? "\t" : null;
                if (seq == null) return;
                e.Handled = true;
                Send(seq);
            }, RoutingStrategies.Tunnel);

            // Keys a phone keyboard doesn't have, like Termux's extra-keys row.
            var keys = new WrapPanel();
            ctrlBtn = ExtraKey("Ctrl", delegate { ctrl = !ctrl; ctrlBtn.Primary = ctrl; ctrlBtn.InvalidateVisual(); });
            keys.Children.Add(ExtraKey("Esc", delegate { Send("\x1b"); }));
            keys.Children.Add(ExtraKey("Tab", delegate { Send("\t"); }));
            keys.Children.Add(ctrlBtn);
            keys.Children.Add(ExtraKey("↑", delegate { Send(Arrow('A')); }));
            keys.Children.Add(ExtraKey("↓", delegate { Send(Arrow('B')); }));
            keys.Children.Add(ExtraKey("←", delegate { Send(Arrow('D')); }));
            keys.Children.Add(ExtraKey("→", delegate { Send(Arrow('C')); }));
            keys.Children.Add(ExtraKey("Ctrl+C", delegate { Send("\x03"); }));
            keys.Children.Add(ExtraKey("Enter", delegate { Send("\r"); }));

            var close = MainView.Big(new FlatButton("Close", false));
            close.Click += delegate { Close(); };
            var title = MainView.Row(Ui.Label(command == null ? host + ": shell" : host + " $ " + command, Ui.Amber, true), close);

            var bottom = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 0, 0), Children = { keys, input } };
            var root = new DockPanel { Margin = new Thickness(8) };
            DockPanel.SetDock(title, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            title.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(title);
            root.Children.Add(bottom);
            root.Children.Add(new Border { BorderBrush = Ui.B(Ui.LineAccent), BorderThickness = new Thickness(1), Child = view });
            Content = root;

            view.Resized += delegate(int cols, int rows) { if (shell != null) try { shell.ChangeWindowSize((uint)cols, (uint)rows, 0, 0); } catch { } };
            view.Touched += delegate { input.Focus(); };
            MainView.HoldForMenu(view, new[] {
                MainView.Item("Paste", async delegate { var c = Clipboard(); var t = c != null ? await c.TryGetTextAsync() : null; if (!string.IsNullOrEmpty(t)) Send(t); }),
                MainView.Item("Copy screen", async delegate { var c = Clipboard(); if (c != null) await c.SetTextAsync(view.ScreenText()); }) });
            Start();
        }

        IClipboard Clipboard() { var t = TopLevel.GetTopLevel(this); return t != null ? t.Clipboard : null; }

        static FlatButton ExtraKey(string text, Action act)
        {
            var b = MainView.KeepsKeyboard(MainView.Big(new FlatButton(text, false) { Margin = new Thickness(0, 0, 6, 6) }));
            b.Click += delegate { act(); };
            return b;
        }

        string Arrow(char c) { return (view.Term.ApplicationCursor ? "\x1bO" : "\x1b[") + c; }

        async void Start()
        {
            int cols = view.Term.Cols, rows = view.Term.Rows;
            try { shell = await System.Threading.Tasks.Task.Run(() => remote.OpenShell(host, cols, rows)); }
            catch (Exception ex) { view.Feed("Couldn't open a terminal: " + ex.Message + "\r\n"); return; }
            shell.DataReceived += delegate(object s, Renci.SshNet.Common.ShellDataEventArgs e) { view.Feed(e.Data); };
            shell.Closed += delegate { view.Feed("\r\n[the terminal closed. Tap Close to go back.]\r\n"); };
            view.Responder = Send; // replies the terminal must make, like cursor position reports
            if (command != null) shell.WriteLine(command);
            input.Focus();
        }

        void OnTyped()
        {
            if (resetting) return;
            string t = input.Text ?? "";
            string sent;
            if (t.Length < Sentinel.Length) sent = new string('\x7f', Sentinel.Length - t.Length); // backspace(s)
            else sent = t.StartsWith(Sentinel) ? t.Substring(Sentinel.Length) : t.Trim();
            sent = sent.Replace("\n", "\r");
            if (ctrl && sent.Length == 1 && char.IsLetter(sent[0]))
            {
                sent = ((char)(char.ToUpperInvariant(sent[0]) - 64)).ToString(); // Ctrl+letter
                ctrl = false;
                ctrlBtn.Primary = false;
                ctrlBtn.InvalidateVisual();
            }
            resetting = true;
            input.Text = Sentinel;
            input.CaretIndex = Sentinel.Length;
            resetting = false;
            Send(sent);
        }

        void Send(string text)
        {
            if (shell == null || text.Length == 0) return;
            try { var b = Encoding.UTF8.GetBytes(text); shell.Write(b, 0, b.Length); shell.Flush(); } catch { }
        }

        void Close()
        {
            if (shell != null) shell.Dispose();
            closed();
        }
    }

    // Draws an XtermSharp screen in a monospace grid and sizes the terminal to fit.
    class TerminalView : Control, ITerminalDelegate
    {
        public readonly Terminal Term;
        public event Action<int, int> Resized;
        public event Action Touched;
        public Action<string> Responder;
        readonly Typeface face = new Typeface(Ui.Font), bold = new Typeface(Ui.Font, FontStyle.Normal, FontWeight.Bold);
        const double FontSize = 12;
        readonly double cw, ch;
        bool redrawQueued;

        public TerminalView()
        {
            Term = new Terminal(this, new TerminalOptions { Cols = 80, Rows = 24, Scrollback = 1000, TermName = "xterm-256color" });
            var ft = new FormattedText("MMMMMMMMMM", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, FontSize, Brushes.White);
            cw = ft.Width / 10;
            ch = Math.Ceiling(ft.Height);
            ClipToBounds = true;
            Focusable = true;
        }

        public void Feed(byte[] data) { Dispatcher.UIThread.Post(delegate { Term.Feed(data, data.Length); Redraw(); }); }
        public void Feed(string text) { Feed(Encoding.UTF8.GetBytes(text)); }

        void Redraw()
        {
            if (redrawQueued) return;
            redrawQueued = true;
            Dispatcher.UIThread.Post(delegate { redrawQueued = false; InvalidateVisual(); }, DispatcherPriority.Render);
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);
            int cols = Math.Max(20, (int)((e.NewSize.Width - 8) / cw)), rows = Math.Max(5, (int)((e.NewSize.Height - 8) / ch));
            if (cols == Term.Cols && rows == Term.Rows) return;
            Term.Resize(cols, rows);
            if (Resized != null) Resized(cols, rows);
            Redraw();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (Touched != null) Touched();
        }

        // xterm colours: 0-15 the classic palette, 16-231 a 6x6x6 cube, 232-255 greys. 256 is the default.
        static readonly Color[] Basic =
        {
            Color.FromRgb(0, 0, 0), Color.FromRgb(205, 49, 49), Color.FromRgb(13, 188, 121), Color.FromRgb(229, 229, 16),
            Color.FromRgb(36, 114, 200), Color.FromRgb(188, 63, 188), Color.FromRgb(17, 168, 205), Color.FromRgb(229, 229, 229),
            Color.FromRgb(102, 102, 102), Color.FromRgb(241, 76, 76), Color.FromRgb(35, 209, 139), Color.FromRgb(245, 245, 67),
            Color.FromRgb(59, 142, 234), Color.FromRgb(214, 112, 214), Color.FromRgb(41, 184, 219), Color.FromRgb(255, 255, 255),
        };

        public static Color ColorOf(int c, Color fallback)
        {
            if (c < 16) return Basic[c];
            if (c < 232) { c -= 16; return Color.FromRgb(Cube(c / 36), Cube(c / 6 % 6), Cube(c % 6)); }
            if (c < 256) { byte g = (byte)(8 + (c - 232) * 10); return Color.FromRgb(g, g, g); }
            return fallback;
        }

        static byte Cube(int v) { return (byte)(v == 0 ? 0 : 55 + v * 40); }

        public override void Render(DrawingContext g)
        {
            g.FillRectangle(Ui.B(Ui.Bg), new Rect(Bounds.Size));
            var buf = Term.Buffer;
            for (int r = 0; r < Term.Rows; r++)
            {
                var line = buf.Lines[buf.YDisp + r];
                int c = 0;
                while (c < Term.Cols)
                {
                    int attr = line[c].Attribute, start = c;
                    var sb = new StringBuilder();
                    for (; c < Term.Cols && line[c].Attribute == attr; c++)
                    {
                        var cd = line[c];
                        if (cd.Width == 0) continue;
                        sb.Append(cd.Code == 0 ? " " : char.ConvertFromUtf32(cd.Code));
                    }
                    int flags = attr >> 18, fgi = (attr >> 9) & 0x1ff, bgi = attr & 0x1ff;
                    Color fg = ColorOf(fgi, Ui.Text), bg = ColorOf(bgi, Ui.Bg);
                    if ((flags & 1) != 0 && fgi < 8) fg = Basic[fgi + 8];  // bold brightens the classic colours
                    if ((flags & 8) != 0) { var t = fg; fg = bg; bg = t; } // inverse
                    var rect = new Rect(4 + start * cw, 4 + r * ch, (c - start) * cw, ch);
                    if (bg != Ui.Bg) g.FillRectangle(Ui.B(bg), rect);
                    string text = sb.ToString();
                    if (text.Trim().Length == 0 || (flags & 16) != 0) continue; // blank, or invisible
                    var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                               (flags & 1) != 0 ? bold : face, FontSize, Ui.B(fg));
                    g.DrawText(ft, rect.TopLeft);
                }
            }
            if (!Term.CursorHidden && buf.YBase == buf.YDisp)
                g.FillRectangle(new SolidColorBrush(Ui.Amber, 0.6), new Rect(4 + buf.X * cw, 4 + buf.Y * ch, cw, ch));
        }

        public string ScreenText()
        {
            var sb = new StringBuilder();
            var buf = Term.Buffer;
            for (int r = 0; r < Term.Rows; r++) sb.AppendLine(buf.Lines[buf.YDisp + r].TranslateToString(true, 0, -1).ToString());
            return sb.ToString().TrimEnd() + "\n";
        }

        // ITerminalDelegate: only Send matters here (replies the terminal must make to the program).
        public void Send(byte[] data) { if (Responder != null) Responder(Encoding.UTF8.GetString(data)); }
        public void ShowCursor(Terminal source) { }
        public void SetTerminalTitle(Terminal source, string title) { }
        public void SetTerminalIconTitle(Terminal source, string title) { }
        void ITerminalDelegate.SizeChanged(Terminal source) { }
        public string WindowCommand(Terminal source, WindowManipulationCommand command, params int[] args) { return null; }
        public bool IsProcessTrusted() { return true; }
    }
}
