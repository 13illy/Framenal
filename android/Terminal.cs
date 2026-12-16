// Framenal for Android: the main screen's terminal, a real one (pty over SSH), so sudo, top and prompts just work.
// XtermSharp does the xterm emulation; this file draws its screen and turns the phone keyboard into key presses.
using System;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Renci.SshNet;
using XtermSharp;
using Color = Avalonia.Media.Color;
using Point = Avalonia.Point;

namespace Framenal
{
    class TerminalScreen : UserControl
    {
        readonly Remote remote;
        readonly TerminalView view = new TerminalView();
        readonly TextBox input = MainView.Input("Type here (sent as you type)");
        readonly FlatButton ctrlBtn;
        IShell shell;
        readonly WrapPanel choices = new WrapPanel { IsVisible = false };
        string shownChoices = "";
        CommandHistory history = new CommandHistory();
        readonly System.Collections.Generic.List<string> sentHere = new System.Collections.Generic.List<string>();
        int lastLength;
        bool ctrl;
        int generation; // which Open() is current, so a slow old connection can't take over

        public TerminalScreen(Remote remote)
        {
            this.remote = remote;

            // Line editing: the line stays in the box, where it can be fixed like any text, and Enter sends it.
            // With the box empty, Keys go straight to the headset (Enter, Backspace, arrows), for prompts and programs like top.
            input.PlaceholderText = MainView.Hint("Type a line, Enter sends it");
            TextInputOptions.SetReturnKeyType(input, TextInputReturnKeyType.Send);
            input.TextChanged += delegate { OnTyped(); };
            input.AddHandler(KeyDownEvent, delegate(object s, KeyEventArgs e)
            {
                bool empty = string.IsNullOrEmpty(input.Text);
                Dir dir = e.Key == Key.Up ? Dir.Up : e.Key == Key.Down ? Dir.Down : e.Key == Key.Left ? Dir.Left : e.Key == Key.Right ? Dir.Right : Dir.None;
                if (dir != Dir.None) { if (!ArrowInBox(dir)) { e.Handled = true; ArrowPressed(dir); } return; }
                string seq = e.Key == Key.Enter ? "\r" : e.Key == Key.Tab ? "\t" : empty && e.Key == Key.Back ? "\x7f" : null;
                if (seq == null) return;
                e.Handled = true;
                SendLine(seq);
            }, RoutingStrategies.Tunnel);

            // Keys a phone keyboard doesn't have, like Termux's extra-Keys row. Hold any of them to see what it does.
            ctrlBtn = ExtraKey("Ctrl", "Ctrl: tap it, then a letter, for Ctrl+that letter (Ctrl+D ends the shell)",
                               delegate { ctrl = !ctrl; ctrlBtn.Primary = ctrl; ctrlBtn.InvalidateVisual(); });
            Keys.Children.Add(ExtraKey("Esc", "Esc: the Escape key (leaves menus, vim's insert mode)", delegate { Send("\x1b"); }));
            Keys.Children.Add(ExtraKey("Tab", "Tab: finishes the name you're typing", delegate { SendLine("\t"); }));
            Keys.Children.Add(ctrlBtn);
            Keys.Children.Add(ExtraKey("Stop", "Stop: sends Ctrl+C, which cancels the command that's running", AskStop));
            Keys.Children.Add(ExtraKey("Enter", "Enter: sends the line", delegate { SendLine("\r"); }));
            // On the right, under the thumb, with where you are in the history ("3/12") over it while going back.
            Keys.Children.Add(new Panel { Margin = new Thickness(1, 0), Children = { new Wheel(d => { Prefs.Buzz(true); ArrowPressed(d); }), counter } });
            foreach (var k in Keys.Children) if (k is FlatButton) { k.Width = double.NaN; k.Margin = new Thickness(1, 0); }

            // Stop explains itself the first time, until you've said yes once.
            var stopText = Ui.Label(L.T("Stop sends Ctrl+C to the headset. It cancels the command that's running now (a download, a loop, " +
                                    "an install). The shell stays connected."), Ui.Text);
            stopText.TextWrapping = TextWrapping.Wrap;
            var stopYes = MainView.KeepsKeyboard(MainView.Big(new FlatButton(L.T("STOP IT"), true)));
            var stopNo = MainView.KeepsKeyboard(MainView.Big(new FlatButton(L.T("Cancel"), false)));
            stopYes.Click += delegate { stopAsk.IsVisible = false; try { System.IO.File.WriteAllText(StopLearned, ""); } catch { } Send("\x03"); };
            stopNo.Click += delegate { stopAsk.IsVisible = false; };
            stopAsk = new StackPanel { Spacing = 8, IsVisible = false, Children = { stopText,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { stopNo, stopYes } } } };

            var bottom = new StackPanel { Spacing = 6, Margin = new Thickness(0, 8, 0, 0), Children = { stopAsk, choices, Keys, new Panel { ClipToBounds = true, Children = { input, overlay } } } };
            input.CaretBrush = Ui.B(Ui.Amber);
            input.LayoutUpdated += delegate { if (overlay.IsVisible) PlaceOverlay(); };
            view.Changed += OnScreenChanged;
            var root = new DockPanel();
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);
            Screen.Children.Add(new Border { BorderBrush = Ui.B(Ui.LineAccent), BorderThickness = new Thickness(1), Child = view });
            root.Children.Add(Screen);
            Content = root;

            view.Resized += delegate(int cols, int rows) { if (shell != null) try { shell.Resize(cols, rows); } catch { } };
            view.Touched += delegate { input.Focus(); };
            MainView.HoldForMenu(input, new[] {
                MainView.Item("Paste", async delegate { var c = Clipboard(); var t = c != null ? await c.TryGetTextAsync() : null; if (!string.IsNullOrEmpty(t)) { input.Text = (input.Text ?? "") + t; input.CaretIndex = input.Text.Length; } }),
                MainView.Item("Copy", async delegate { var c = Clipboard(); if (c != null && !string.IsNullOrEmpty(input.Text)) await c.SetTextAsync(input.Text); }) }); // the real text, even when it shows as blocks
            MainView.HoldForMenu(view, new[] {
                MainView.Item("Paste", async delegate { var c = Clipboard(); var t = c != null ? await c.TryGetTextAsync() : null; if (!string.IsNullOrEmpty(t)) Paste(t); }),
                MainView.Item("Copy screen", async delegate { var c = Clipboard(); if (c != null) await c.SetTextAsync(view.ScreenText()); }) });
        }

        public readonly Panel Screen = new Panel();
        public readonly Avalonia.Controls.Primitives.UniformGrid Keys = new Avalonia.Controls.Primitives.UniformGrid { Rows = 1 }; // one row of equal keys across the width

        bool atPassword;
        readonly TextBlock counter = new TextBlock
        {
            FontFamily = Ui.Font, FontSize = 10, Foreground = Ui.B(Ui.Bg), Background = Ui.B(Ui.Amber), Padding = new Thickness(3, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, IsVisible = false
        };

        void ShowCounter()
        {
            counter.IsVisible = Prefs.WheelCounter && history.Back > 0;
            counter.Text = history.Back + "/" + history.Count;
        }

        // At a password prompt the whole line is blocks (unless Settings says show it). Elsewhere only the secret part of a
        // line (password=..., token ..., and IP addresses if asked) shows as blocks, also when the wheel brings it back:
        // the box keeps the real text, drawn see-through, with the masked copy laid exactly over it. Copy copies the real text.
        readonly TextBlock overlay = new TextBlock { Foreground = Ui.B(Ui.Text), IsHitTestVisible = false, IsVisible = false,
                                                     HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        string shown = "";

        void UpdateMask(string t)
        {
            bool dots = atPassword && !Prefs.ShowPasswords;
            shown = dots ? new string('\u2022', t.Length) : atPassword ? t : Prefs.Mask(t);
            bool partial = !dots && shown != t;
            // A secret in the line also gets the password keyboard: no suggestions strip, nothing learned.
            bool password = atPassword || partial;
            if (MainView.IsSecret(input) != password || (input.PasswordChar != '\0') != dots) MainView.Secret(input, password, dots);
            // The real characters, with the secret ones drawn as solid amber blocks of exactly their own width.
            overlay.Inlines.Clear();
            for (int i = 0; i < t.Length && partial; )
            {
                bool hidden = shown[i] != t[i];
                int j = i;
                while (j < t.Length && (shown[j] != t[j]) == hidden) j++;
                var run = new Avalonia.Controls.Documents.Run(t.Substring(i, j - i));
                if (hidden) { run.Foreground = Ui.B(Ui.Amber); run.Background = Ui.B(Ui.Amber); }
                overlay.Inlines.Add(run);
                i = j;
            }
            overlay.IsVisible = partial;
            input.Foreground = partial ? Brushes.Transparent : Ui.B(Ui.Text);
            if (partial) PlaceOverlay();
        }

        // Over the box's own text, wherever it has scrolled to.
        void PlaceOverlay()
        {
            var p = input.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault();
            if (p == null) return;
            var at = p.TranslatePoint(new Point(0, 0), (Visual)overlay.Parent);
            if (at == null) return;
            overlay.FontFamily = p.FontFamily;
            overlay.FontSize = p.FontSize;
            overlay.FontWeight = p.FontWeight;
            overlay.LetterSpacing = p.LetterSpacing;
            overlay.Margin = new Thickness(at.Value.X, at.Value.Y, 0, 0);
            overlay.Height = p.Bounds.Height;
        }

        public void PrefsChanged() { OnTyped(); if (counter.IsVisible) ShowCounter(); }

        public bool IsOpen { get { return shell != null; } }
        public string Typed { get { return input.Text ?? ""; } }
        public event Action Ended; // the shell closed by itself (exit, or the headset went away)

        // Text from the app itself (not the headset), in one of the app's colours.
        public void Print(string text, Color c)
        {
            Dispatcher.UIThread.Post(delegate
            {
                // 256-colour code (38;5): XtermSharp throws on 24-bit colour (38;2).
                int code = 16 + 36 * (c.R * 5 / 255) + 6 * (c.G * 5 / 255) + c.B * 5 / 255;
                view.Feed("\x1b[38;5;" + code + "m" + text.Replace("\r", "").Replace("\n", "\r\n") + "\x1b[0m");
            });
        }

        // Types a command at the prompt and runs it, as if typed in the box.
        public void Run(string command)
        {
            input.Text = "";
            history.Add(command);
            sentHere.Add(command);
            Send(command + "\r");
        }

        public void ScrollToBottom() { view.ScrollToBottom(); }

        public void Close()
        {
            generation++;
            var s = shell;
            shell = null;
            if (s != null) try { s.Dispose(); } catch { }
        }

        IClipboard Clipboard() { var t = TopLevel.GetTopLevel(this); return t != null ? t.Clipboard : null; }

        static FlatButton ExtraKey(string text, string help, Action act)
        {
            // Not Big(): its buzz would also fire when a hold shows the help. This key buzzes only when it's pressed.
            var b = MainView.KeepsKeyboard(new FlatButton(L.T(text), false) { Height = MainView.Touch, Margin = new Thickness(0, 0, 6, 6) });
            bool held = false;
            IDisposable timer = null;
            b.Click += delegate { if (held) held = false; else { Prefs.Buzz(false); act(); } }; // a hold shows the help instead of pressing the key
            if (help == null) return b;
            var tip = new Flyout { Content = new TextBlock { Text = L.T(help), TextWrapping = TextWrapping.Wrap, MaxWidth = 280, Foreground = Ui.B(Ui.Text) } };
            b.AddHandler(PointerPressedEvent, delegate
            {
                held = false;
                timer = DispatcherTimer.RunOnce(delegate { held = true; tip.ShowAt(b); }, TimeSpan.FromMilliseconds(500));
            }, RoutingStrategies.Tunnel, true);
            b.AddHandler(PointerReleasedEvent, delegate { if (timer != null) timer.Dispose(); }, RoutingStrategies.Tunnel, true);
            return b;
        }

        static readonly string StopLearned = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "stop-explained");
        StackPanel stopAsk;

        void AskStop()
        {
            if (System.IO.File.Exists(StopLearned)) Send("\x03"); else stopAsk.IsVisible = true;
        }

        string Arrow(char c) { return (view.Term.ApplicationCursor ? "\x1bO" : "\x1b[") + c; }

        // Opens a shell on the headset (closing any old one). Throws if it can't, for the caller to explain.
        public async System.Threading.Tasks.Task Open(string host)
        {
            Close();
            int mine = generation, cols = view.Term.Cols, rows = view.Term.Rows;
            var s = await System.Threading.Tasks.Task.Run(() => remote.OpenShell(host, cols, rows));
            if (mine != generation) { s.Dispose(); return; } // closed or reopened while connecting
            shell = s;
            try { s.Resize(view.Term.Cols, view.Term.Rows); } catch { } // layout may have resized it meanwhile
            s.Data += delegate(byte[] data) { view.Feed(data); };
            s.Closed += delegate
            {
                Dispatcher.UIThread.Post(delegate
                {
                    if (shell != s) return; // we closed it ourselves
                    shell = null;
                    if (Ended != null) Ended();
                });
            };
            view.Responder = Send; // replies the terminal must make, like cursor position reports
            LoadHistory();
        }

        // Ctrl armed: the next letter typed becomes Ctrl+letter, sent straight away instead of going in the box.
        void OnTyped()
        {
            string t = input.Text ?? "";
            UpdateMask(t);
            view.Preview = shown; // what you type shows at the cursor too, masked the same way
            if (t.Contains('\n')) { input.Text = t.Replace("\r", "").Replace("\n", ""); SendLine("\r"); return; } // some keyboards type Enter as text
            int caret = input.CaretIndex;
            bool added = t.Length == lastLength + 1 && caret > 0 && caret <= t.Length;
            lastLength = t.Length;
            if (!ctrl || !added || !char.IsAsciiLetter(t[caret - 1])) return;
            char letter = t[caret - 1];
            ctrl = false;
            ctrlBtn.Primary = false;
            ctrlBtn.InvalidateVisual();
            input.Text = t.Remove(caret - 1, 1);
            input.CaretIndex = caret - 1;
            Send(((char)(char.ToUpperInvariant(letter) - 64)).ToString());
        }

        // After each screen update: hide typing at a password prompt, and offer buttons for a choice like [Y/n].
        void OnScreenChanged()
        {
            string line = view.CursorLine();
            bool secret = Prompts.IsPassword(line);
            if (secret != atPassword)
            {
                atPassword = secret;
                OnTyped();
            }
            var opts = Prompts.Choices(line);
            string key = string.Join("/", opts);
            if (key == shownChoices) return;
            shownChoices = key;
            choices.Children.Clear();
            foreach (var o in opts)
            {
                var answer = o;
                choices.Children.Add(ExtraKey(answer, null, delegate { input.Text = ""; Send(answer + "\r"); }));
                ((FlatButton)choices.Children[choices.Children.Count - 1]).Primary = true;
            }
            choices.IsVisible = opts.Count > 0;
        }

        // At the shell prompt, Up/Down bring earlier lines into the box to edit, and Left/Right move in the box's text.
        // Anywhere else (a menu, a REPL, top, less, vim) arrows go to the program.
        void ArrowPressed(Dir d)
        {
            if (ArrowInBox(d))
            {
                int c = input.CaretIndex + (d == Dir.Right ? 1 : -1);
                input.CaretIndex = Math.Max(0, Math.Min((input.Text ?? "").Length, c));
                return;
            }
            if (!view.Term.Buffers.IsAlternateBuffer && (d == Dir.Up || d == Dir.Down) && Prompts.IsShellPrompt(view.CursorLine()))
            {
                if (!history.Any) return; // nothing to bring back yet; don't let bash type its own copy into the terminal
                input.Text = d == Dir.Up ? history.Up() : history.Down();
                input.CaretIndex = input.Text.Length;
                ShowCounter();
                return;
            }
            Send(Arrow("?ABCD"[(int)d]));
        }

        // Starts Up/Down history with the headset's saved shell history (bash writes it when a shell exits).
        async void LoadHistory()
        {
            var lines = new System.Collections.Generic.List<string>();
            try { await remote.Run("tail -n 200 ~/.bash_history 2>/dev/null", delegate(string t, bool err) { if (!err) lines.Add(t.TrimEnd('\n')); }, System.Threading.CancellationToken.None); }
            catch { return; }
            var h = new CommandHistory(); // saved lines first, then anything sent while they loaded
            foreach (var l in lines) if (l.Trim().Length > 0) h.Add(l);
            foreach (var l in sentHere) h.Add(l);
            history = h;
        }

        bool ArrowInBox(Dir d)
        {
            return (d == Dir.Left || d == Dir.Right) && !string.IsNullOrEmpty(input.Text) && !view.Term.Buffers.IsAlternateBuffer;
        }

        // Sends the line in the box (if any) followed by key, e.g. Enter or Tab (for completion), and empties the box.
        void SendLine(string key)
        {
            string line = input.Text ?? "";
            if (line.Trim().Length > 0 && !atPassword) { history.Add(line); sentHere.Add(line); } // never remember a password
            input.Text = "";
            counter.IsVisible = false; // back on the live line
            Send(line.Replace("\n", "\r") + key);
        }

        // Bash turns on bracketed paste, so a pasted block lands at the prompt to check, instead of running line by line.
        void Paste(string text)
        {
            Send(view.Term.BracketedPasteMode ? "\x1b[200~" + text + "\x1b[201~" : text);
        }

        void Send(string text)
        {
            if (shell == null || text.Length == 0) return;
            view.ScrollToBottom(); // typing jumps back to the live screen, like other terminals
            try { shell.Send(Encoding.UTF8.GetBytes(text)); } catch { }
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
        double fontSize = 12, cw, ch;    // the font the grid is laid out for, and its cell size
        double zoom = 1, panX, panY;     // pinch zoom on top of that (no re-layout while zoomed in), and where we've panned to
        bool redrawQueued;

        // Touch: one finger scrolls back through output (or pans when zoomed in), two fingers pinch to zoom, a tap brings up the keyboard.
        readonly System.Collections.Generic.Dictionary<int, Point> touches = new System.Collections.Generic.Dictionary<int, Point>();
        double pinchStartDist, pinchStartZoom, scrollAccum, travel;
        bool pinched;

        public TerminalView()
        {
            Term = new Terminal(this, new TerminalOptions { Cols = 80, Rows = 24, Scrollback = 1000, TermName = "xterm-256color" });
            MeasureCell();
            ClipToBounds = true;
            Focusable = true;
        }

        void MeasureCell()
        {
            var ft = new FormattedText("0123456789", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, fontSize, Brushes.White);
            cw = ft.Width / 10;
            ch = Math.Ceiling(ft.Height);
        }

        public event Action Changed;
        string preview = "";

        // Text typed in the box but not sent yet, drawn at the cursor so it reads like typing in the terminal.
        public string Preview { get { return preview; } set { preview = value ?? ""; Redraw(); } }

        public void Feed(byte[] data)
        {
            Dispatcher.UIThread.Post(delegate
            {
                // XtermSharp throws on a few codes it doesn't know (24-bit colour, 38;2): skip the rest of that piece, don't crash.
                try { Term.Feed(data, data.Length); } catch (NotImplementedException) { }
                if (zoom == 1) ShowCursorLine();
                Redraw();
                if (Changed != null) Changed();
            });
        }

        // The cursor's line, up to the cursor: where a prompt like "Password:" or "[Y/n]" would be.
        public string CursorLine()
        {
            var buf = Term.Buffer;
            return buf.Lines[buf.YBase + buf.Y].TranslateToString(true, 0, buf.X).ToString();
        }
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
            Fit();
        }

        // Sizes the terminal (columns x rows) to fill the view at the current font size.
        void Fit()
        {
            int cols = Math.Max(20, (int)((Bounds.Width - 8) / cw)), rows = Math.Max(5, (int)((Bounds.Height - 8) / ch));
            if (cols != Term.Cols || rows != Term.Rows)
            {
                Term.Resize(cols, rows);
                if (Resized != null) Resized(cols, rows);
            }
            panY = 0;
            ShowCursorLine();
        }

        // Shorter than 5 rows (landscape with the keyboard up): keep the cursor's line, the prompt, in view.
        void ShowCursorLine()
        {
            if (zoom == 1) Pan(0, 4 + (Term.Buffer.Y + 1) * ch - Bounds.Height - panY);
            else Pan(0, 0);
        }

        void Pan(double dx, double dy)
        {
            panX = Math.Max(0, Math.Min(panX + dx, 8 + Term.Cols * cw * zoom - Bounds.Width));
            panY = Math.Max(0, Math.Min(panY + dy, 8 + Term.Rows * ch * zoom - Bounds.Height));
            Redraw();
        }

        // Zoomed in with more text to the right: a drag to the left pans the text, rather than opening the quick commands.
        public bool PansLeftward { get { return zoom > 1.01 && panX < 8 + Term.Cols * cw * zoom - Bounds.Width - 1; } }

        public void ScrollToBottom()
        {
            if (Term.Buffer.YDisp == Term.Buffer.YBase) return;
            Term.ScrollLines(Term.Buffer.YBase - Term.Buffer.YDisp, false);
            Redraw();
        }

        static double Dist(Point a, Point b) { var d = a - b; return Math.Sqrt(d.X * d.X + d.Y * d.Y); }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            touches[e.Pointer.Id] = e.GetPosition(this);
            e.Pointer.Capture(this);
            if (touches.Count == 1) { travel = 0; pinched = false; scrollAccum = 0; }
            if (touches.Count == 2)
            {
                var p = new System.Collections.Generic.List<Point>(touches.Values);
                pinchStartDist = Math.Max(1, Dist(p[0], p[1]));
                pinchStartZoom = zoom;
                pinched = true;
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            Point last;
            if (!touches.TryGetValue(e.Pointer.Id, out last)) return;
            var now = e.GetPosition(this);
            touches[e.Pointer.Id] = now;
            var d = now - last;
            travel += Math.Abs(d.X) + Math.Abs(d.Y);
            if (touches.Count >= 2)
            {
                var p = new System.Collections.Generic.List<Point>(touches.Values);
                zoom = Math.Max(0.5, Math.Min(4, pinchStartZoom * Dist(p[0], p[1]) / pinchStartDist));
                Pan(0, 0);
            }
            else if (!pinched && zoom > 1.01) Pan(-d.X, -d.Y);
            else if (!pinched)
            {
                // Finger down shows older output.
                scrollAccum += d.Y;
                int lines = (int)(scrollAccum / (ch * zoom));
                if (lines != 0) { scrollAccum -= lines * ch * zoom; Term.ScrollLines(-lines, false); Redraw(); }
            }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            touches.Remove(e.Pointer.Id);
            if (touches.Count > 0) return;
            if (pinched)
            {
                // Zoomed out: lay the terminal out again at the smaller font, so more columns fit. Zoomed in: keep it, to pan around.
                if (zoom < 0.97 || Math.Abs(zoom - 1) < 0.05)
                {
                    fontSize = Math.Max(6, Math.Min(24, fontSize * zoom));
                    zoom = 1;
                    MeasureCell();
                    Fit();
                }
            }
            else if (travel < 12 && Touched != null) Touched();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            touches.Remove(e.Pointer.Id);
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
            using var _ = g.PushTransform(Matrix.CreateTranslation(-panX, -panY));
            double cw = this.cw * zoom, ch = this.ch * zoom, size = fontSize * zoom;
            var buf = Term.Buffer;
            for (int r = 0; r < Term.Rows; r++)
            {
                var line = buf.Lines[buf.YDisp + r];
                // Settings' Privacy switches: secrets (and IP addresses, if asked) in the output draw as amber blocks. The
                // buffer keeps the real text, so turning a switch back shows it again and copying gives the real text.
                var cells = new char[Term.Cols];
                for (int i = 0; i < cells.Length; i++) cells[i] = line[i].Width == 0 || line[i].Code < 32 || line[i].Code > 0xFFFF ? ' ' : (char)line[i].Code;
                string real = new string(cells), masked = Prefs.Mask(real);
                int c = 0;
                while (c < Term.Cols)
                {
                    int attr = line[c].Attribute, start = c;
                    while (c < Term.Cols && line[c].Attribute == attr) c++;
                    int flags = attr >> 18, fgi = (attr >> 9) & 0x1ff, bgi = attr & 0x1ff;
                    Color fg = ColorOf(fgi, Ui.Text), bg = ColorOf(bgi, Ui.Bg);
                    if ((flags & 1) != 0 && fgi < 8) fg = Basic[fgi + 8];  // bold brightens the classic colours
                    if ((flags & 8) != 0) { var t = fg; fg = bg; bg = t; } // inverse
                    var rect = new Rect(4 + start * cw, 4 + r * ch, (c - start) * cw, ch);
                    if (bg != Ui.Bg) g.FillRectangle(Ui.B(bg), rect);
                    if ((flags & 16) != 0) continue; // invisible
                    // One character per cell, so the grid lines up even if the phone's "monospace" font isn't quite.
                    for (int i = start; i < c; i++)
                    {
                        var cd = line[i];
                        if (masked[i] != real[i]) { g.FillRectangle(Ui.B(Ui.Amber), new Rect(4 + i * cw, rect.Y, cw, ch)); continue; }
                        if (cd.Width == 0 || cd.Code <= 32) continue;
                        var ft = Glyph(cd.Code, (flags & 1) != 0, fg, size);
                        g.DrawText(ft, new Point(4 + i * cw + (cw * cd.Width - ft.Width) / 2, rect.Y));
                    }
                }
            }
            if (buf.YBase != buf.YDisp) return;
            double px = 4 + buf.X * cw, py = 4 + buf.Y * ch;
            if (preview.Length > 0)
            {
                g.FillRectangle(Ui.B(Ui.Bg), new Rect(px, py, preview.Length * cw, ch));
                foreach (char pc in preview)
                {
                    var ft = Glyph(pc, false, Ui.Amber, size);
                    g.DrawText(ft, new Point(px + (cw - ft.Width) / 2, py));
                    px += cw;
                }
            }
            if (!Term.CursorHidden) g.FillRectangle(new SolidColorBrush(Ui.Amber, 0.6), new Rect(px, py, cw, ch));
        }

        // Shaped characters, kept between frames: shaping every cell on every redraw is slow on a phone.
        readonly System.Collections.Generic.Dictionary<(int, bool, Color), FormattedText> glyphs = new System.Collections.Generic.Dictionary<(int, bool, Color), FormattedText>();
        double glyphSize;

        FormattedText Glyph(int code, bool isBold, Color fg, double size)
        {
            if (size != glyphSize || glyphs.Count > 4000) { glyphs.Clear(); glyphSize = size; }
            FormattedText ft;
            if (glyphs.TryGetValue((code, isBold, fg), out ft)) return ft;
            string s = code > 0x10FFFF || (code >= 0xD800 && code <= 0xDFFF) ? "\uFFFD" : char.ConvertFromUtf32(code); // bad bytes in output
            ft = new FormattedText(s, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, isBold ? bold : face, size, Ui.B(fg));
            glyphs[(code, isBold, fg)] = ft;
            return ft;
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
