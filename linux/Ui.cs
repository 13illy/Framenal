// Framenal's look on Linux: the same colours as the Windows app, plus the flat buttons and inputs.
using System;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Framenal
{
    static class Ui
    {
        public static readonly Color Bg = Color.FromRgb(10, 10, 10);
        public static readonly Color Input = Color.FromRgb(15, 14, 12);
        public static readonly Color Text = Color.FromRgb(232, 226, 212);
        public static readonly Color ButtonText = Color.FromRgb(224, 214, 192);
        public static readonly Color Muted = Color.FromRgb(160, 146, 118);
        public static readonly Color Dim = Color.FromRgb(112, 102, 84);
        public static readonly Color Disabled = Color.FromRgb(84, 78, 66);
        public static readonly Color Amber = Color.FromRgb(232, 184, 74);
        public static readonly Color AmberHover = Color.FromRgb(243, 200, 100);
        public static readonly Color AmberDown = Color.FromRgb(204, 158, 56);
        public static readonly Color Line = Color.FromRgb(68, 64, 56);
        public static readonly Color LineAccent = Color.FromRgb(122, 94, 38);
        public static readonly Color ButtonBorder = Color.FromRgb(96, 80, 48);
        public static readonly Color HoverBg = Color.FromRgb(26, 22, 14);
        public static readonly Color PressBg = Color.FromRgb(40, 33, 20);
        public static readonly Color TipBg = Color.FromRgb(20, 18, 14);
        public static readonly Color Green = Color.FromRgb(84, 180, 88);
        public static readonly Color Red = Color.FromRgb(229, 72, 77);
        public static readonly Color ErrText = Color.FromRgb(240, 122, 110);

        // The colour for each Tone (src/Session.cs), in the enum's order.
        public static Color Of(Tone t) { return new[] { Text, Muted, Dim, Amber, ErrText, Red, Green }[(int)t]; }

        // Consolas on the Windows app; the closest monospace fonts that Linux desktops usually have.
        public static readonly FontFamily Font =
            new FontFamily("Consolas, DejaVu Sans Mono, Noto Sans Mono, Liberation Mono, Ubuntu Mono, Cascadia Mono, monospace");
        public const double UiSize = 13.3;    // 10 pt
        public const double TitleSize = 15.3; // 11.5 pt
        public const double MonoSize = 14;    // 10.5 pt
        public const double CmdSize = 14.6;   // 11 pt
        public const double HeadingSize = 18.6; // 14 pt

        public static IBrush B(Color c) { return new SolidColorBrush(c); }

        public static Typeface Face(bool bold)
        {
            return new Typeface(Font, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal);
        }

        public static double TextWidth(string text, bool bold, double size)
        {
            var ft = new FormattedText(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face(bold), size, Brushes.White);
            return Math.Ceiling(ft.Width);
        }

        // Overrides the Fluent theme's colours so the stock controls (text boxes, tooltips, scrollbars,
        // check boxes) match the rest of the app.
        public static void Apply(Application app)
        {
            var r = app.Resources;
            r["SystemAccentColor"] = Amber;
            r["SystemAccentColorLight1"] = AmberHover;
            r["SystemAccentColorLight2"] = AmberHover;
            r["SystemAccentColorLight3"] = AmberHover;
            r["SystemAccentColorDark1"] = AmberDown;
            r["SystemAccentColorDark2"] = AmberDown;
            r["SystemAccentColorDark3"] = AmberDown;

            foreach (var state in new[] { "", "PointerOver", "Focused", "Disabled" })
            {
                r["TextControlBackground" + state] = B(Input);
                r["TextControlForeground" + state] = B(state == "Disabled" ? Disabled : Text);
            }
            r["TextControlBorderBrush"] = B(ButtonBorder);
            r["TextControlBorderBrushPointerOver"] = B(ButtonBorder);
            r["TextControlBorderBrushFocused"] = B(Amber);
            r["TextControlBorderBrushDisabled"] = B(Line);
            r["TextControlSelectionHighlightColor"] = B(Color.FromRgb(122, 94, 38));
            r["TextControlPlaceholderForeground"] = B(Dim);
            r["TextControlBorderThemeThicknessFocused"] = new Thickness(1);

            r["ToolTipBackground"] = B(TipBg);
            r["ToolTipForeground"] = B(Text);
            r["ToolTipBorderBrush"] = B(ButtonBorder);

            r["CheckBoxForegroundUnchecked"] = B(Text);
            r["CheckBoxForegroundUncheckedPointerOver"] = B(Text);
            r["CheckBoxForegroundChecked"] = B(Text);
            r["CheckBoxForegroundCheckedPointerOver"] = B(Text);
            r["CheckBoxCheckBackgroundStrokeUnchecked"] = B(Amber);
            r["CheckBoxCheckBackgroundStrokeUncheckedPointerOver"] = B(AmberHover);
            r["CheckBoxCheckBackgroundFillChecked"] = B(Amber);
            r["CheckBoxCheckBackgroundFillCheckedPointerOver"] = B(AmberHover);
            r["CheckBoxCheckGlyphForegroundChecked"] = B(Bg);
            r["CheckBoxCheckGlyphForegroundCheckedPointerOver"] = B(Bg);
            r["ControlCornerRadius"] = new CornerRadius(0);
        }

        public static TextBox MakeInput(double fontSize)
        {
            return new TextBox
            {
                FontFamily = Font,
                FontSize = fontSize,
                Height = 32,
                MinHeight = 32,
                Padding = new Thickness(9, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(0),
                BorderThickness = new Thickness(1),
                AcceptsReturn = false,
                TextWrapping = TextWrapping.NoWrap,
            };
        }

        public static TextBlock Label(string text, Color color, bool bold = false, double size = UiSize)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = B(color),
                FontFamily = Font,
                FontSize = size,
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        // A 1 px line, for the borders the Windows app paints by hand.
        public static Border Rule(Color color, Dock side)
        {
            var b = new Border { Background = B(color) };
            if (side == Dock.Top || side == Dock.Bottom) b.Height = 1; else b.Width = 1;
            DockPanel.SetDock(b, side);
            return b;
        }
    }

    // Flat outlined button (or filled amber when Primary), drawn by hand like the Windows app's.
    class FlatButton : Control
    {
        public bool Primary;
        public bool AlignLeft;
        public bool Bold = true;
        string text, badge;
        bool hover, down, keyFocus;

        public event EventHandler Click;

        public FlatButton(string text, bool primary)
        {
            this.text = text;
            Primary = primary;
            Cursor = new Cursor(StandardCursorType.Hand);
            Height = 32;
            FlowDirection = FlowDirection.LeftToRight; // drawn by hand: undo a right-to-left window's mirroring (Render places the text)
            Width = Ui.TextWidth(text, true, Ui.UiSize) + 24;
            Focusable = true;
            VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(this, text);
        }

        public string Text
        {
            get { return text; }
            set { text = value; AutomationProperties.SetName(this, value); InvalidateVisual(); }
        }

        // Screen readers see it as a button.
        protected override AutomationPeer OnCreateAutomationPeer() { return new FlatButtonPeer(this); }

        class FlatButtonPeer : ControlAutomationPeer
        {
            public FlatButtonPeer(Control owner) : base(owner) { }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Button; }
        }

        // Keyboard: Enter or Space presses the button. Marking it handled keeps window-level
        // shortcuts (like Enter = No in Dialog.Confirm) from also firing.
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if ((e.Key == Key.Enter || e.Key == Key.Space) && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                if (IsEffectivelyEnabled && Click != null) Click(this, EventArgs.Empty);
                return;
            }
            base.OnKeyDown(e);
        }

        // The focus ring only shows when focus arrived by keyboard, not after a mouse click.
        protected override void OnGotFocus(FocusChangedEventArgs e)
        {
            keyFocus = e.NavigationMethod != NavigationMethod.Pointer;
            InvalidateVisual();
            base.OnGotFocus(e);
        }

        protected override void OnLostFocus(FocusChangedEventArgs e)
        {
            keyFocus = false;
            InvalidateVisual();
            base.OnLostFocus(e);
        }

        // Small marker drawn at the right edge.
        public string Badge
        {
            get { return badge; }
            set { badge = value; InvalidateVisual(); }
        }

        protected override void OnPointerEntered(Avalonia.Input.PointerEventArgs e) { hover = true; InvalidateVisual(); base.OnPointerEntered(e); }
        protected override void OnPointerExited(Avalonia.Input.PointerEventArgs e) { hover = false; down = false; InvalidateVisual(); base.OnPointerExited(e); }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { down = true; InvalidateVisual(); e.Handled = true; }
            base.OnPointerPressed(e);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            bool wasDown = down;
            down = false;
            InvalidateVisual();
            base.OnPointerReleased(e);
            // Released over the button, not "hover": a touch has no pointer-enter before it (Android, touchscreens).
            bool inside = new Rect(Bounds.Size).Contains(e.GetPosition(this));
            if (wasDown && inside && IsEffectivelyEnabled && Click != null) Click(this, EventArgs.Empty);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsEnabledProperty || change.Property == IsEffectivelyEnabledProperty)
            {
                if (!IsEffectivelyEnabled) { hover = false; down = false; }
                InvalidateVisual();
            }
        }

        public override void Render(DrawingContext g)
        {
            bool enabled = IsEffectivelyEnabled;
            Color fill, border, fg;
            // A disabled primary button is drawn as a plain outline, so it reads as "not yet", not as a dim amber button.
            if (Primary && enabled)
            {
                fill = down ? Ui.AmberDown : hover ? Ui.AmberHover : Ui.Amber;
                border = fill;
                fg = Ui.Bg;
            }
            else
            {
                fill = !enabled ? Ui.Bg : down ? Ui.PressBg : hover ? Ui.HoverBg : Ui.Bg;
                border = !enabled ? Ui.Line : hover ? Ui.Amber : Ui.ButtonBorder;
                fg = enabled ? Ui.ButtonText : Ui.Disabled;
            }
            var w = Bounds.Width;
            var h = Bounds.Height;
            g.FillRectangle(Ui.B(fill), new Rect(0, 0, w, h));
            g.DrawRectangle(new Pen(Ui.B(border), 1), new Rect(0.5, 0.5, w - 1, h - 1));

            double badgeW = string.IsNullOrEmpty(badge) ? 0 : 24;
            double left = AlignLeft ? 10 : 4;
            double maxW = Math.Max(1, w - left - 4 - badgeW);
            var ft = new FormattedText(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                Ui.Face(Bold), Ui.UiSize, Ui.B(fg));
            ft.MaxTextWidth = maxW;
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
            double x = AlignLeft ? left : Math.Max(left, (w - ft.Width) / 2);
            if (AlignLeft && L.Rtl) x = w - left - ft.Width; // right-to-left languages line up on the right
            g.DrawText(ft, new Point(x, Math.Round((h - ft.Height) / 2)));
            if (badgeW > 0)
            {
                var bt = new FormattedText(badge, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    Ui.Face(Bold), Ui.UiSize, Ui.B(enabled ? Ui.Amber : Ui.Disabled));
                g.DrawText(bt, new Point(L.Rtl ? 8 : w - 8 - bt.Width, Math.Round((h - bt.Height) / 2)));
            }
            if (IsFocused && keyFocus)
                g.DrawRectangle(new Pen(Ui.B(Primary ? Ui.Bg : Ui.Amber), 1), new Rect(2.5, 2.5, Math.Max(0, w - 5), Math.Max(0, h - 5)));
        }
    }

    // A dashed rectangle drawn behind the output, inset like the Windows app's.
    class DashedFrame : Control
    {
        public override void Render(DrawingContext g)
        {
            var pen = new Pen(Ui.B(Ui.LineAccent), 1, new DashStyle(new double[] { 4, 2 }, 0));
            g.DrawRectangle(pen, new Rect(14.5, 14.5, Math.Max(0, Bounds.Width - 29), Math.Max(0, Bounds.Height - 27)));
        }
    }

    // A small filled square, for status dots.
    class Dot : Control
    {
        Color color = Ui.Dim;
        public Dot() { Width = 8; Height = 8; VerticalAlignment = VerticalAlignment.Center; }
        public Color Color { get { return color; } set { color = value; InvalidateVisual(); } }
        public override void Render(DrawingContext g) { g.FillRectangle(Ui.B(color), new Rect(0, 0, 8, 8)); }
    }
    // On/off switch with square edges: a square knob in a square track, amber with the knob on the right when on.
    // A ToggleButton underneath, so clicks, Space, focus and screen readers work as usual; only the drawing is ours.
    class SquareSwitch : Avalonia.Controls.Primitives.ToggleButton
    {
        public const double W = 44, H = 22;
        bool hover;
        public bool Hover { get { return hover; } set { hover = value; InvalidateVisual(); } } // the row under the pointer

        public SquareSwitch(string name, bool on)
        {
            IsChecked = on;
            Width = W + 4;
            Height = H + 4;
            Cursor = new Cursor(StandardCursorType.Hand);
            Template = new Avalonia.Controls.Templates.FuncControlTemplate<SquareSwitch>((c, s) => new Panel());
            AutomationProperties.SetName(this, name);
            VerticalAlignment = VerticalAlignment.Center;
        }

        bool keyFocus; // the focus ring only shows when focus arrived by keyboard
        protected override void OnGotFocus(FocusChangedEventArgs e) { keyFocus = e.NavigationMethod != NavigationMethod.Pointer; InvalidateVisual(); base.OnGotFocus(e); }
        protected override void OnLostFocus(FocusChangedEventArgs e) { keyFocus = false; InvalidateVisual(); base.OnLostFocus(e); }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsCheckedProperty || change.Property == IsPointerOverProperty) InvalidateVisual();
        }

        public override void Render(DrawingContext g)
        {
            bool on = IsChecked == true, hot = Hover || IsPointerOver;
            const double k = H - 8; // the knob
            var track = new Rect(2, 2, W, H);
            double kx = on ? track.X + W - 4 - k : track.X + 4;
            if (on)
            {
                g.FillRectangle(Ui.B(hot ? Ui.AmberHover : Ui.Amber), track);
                g.FillRectangle(Ui.B(Ui.Bg), new Rect(kx, track.Y + 4, k, k));
            }
            else
            {
                g.FillRectangle(Ui.B(Ui.Bg), track);
                g.DrawRectangle(new Pen(Ui.B(hot ? Ui.Amber : Ui.Muted), 1), track.Deflate(0.5));
                g.FillRectangle(Ui.B(hot ? Ui.Amber : Ui.Muted), new Rect(kx, track.Y + 4, k, k));
            }
            if (IsFocused && keyFocus)
                g.DrawRectangle(new Pen(Ui.B(Ui.Amber), 1, new DashStyle(new double[] { 1, 2 }, 0)), new Rect(0.5, 0.5, Bounds.Width - 1, Bounds.Height - 1));
        }
    }
}
