// Framenal's shared look: colours, fonts and the flat buttons (used by the app and the installer).
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Framenal
{
    static partial class Theme
    {
        public static readonly Color Bg = Color.FromArgb(10, 10, 10);
        public static readonly Color Input = Color.FromArgb(15, 14, 12);
        public static readonly Color Text = Color.FromArgb(232, 226, 212);
        public static readonly Color ButtonText = Color.FromArgb(224, 214, 192);
        public static readonly Color Muted = Color.FromArgb(160, 146, 118);
        public static readonly Color Dim = Color.FromArgb(112, 102, 84);
        public static readonly Color Disabled = Color.FromArgb(84, 78, 66);
        public static readonly Color Amber = Color.FromArgb(232, 184, 74);
        public static readonly Color AmberHover = Color.FromArgb(243, 200, 100);
        public static readonly Color AmberDown = Color.FromArgb(204, 158, 56);
        public static readonly Color Line = Color.FromArgb(68, 64, 56);
        public static readonly Color LineAccent = Color.FromArgb(122, 94, 38);
        public static readonly Color ButtonBorder = Color.FromArgb(96, 80, 48);
        public static readonly Color HoverBg = Color.FromArgb(26, 22, 14);
        public static readonly Color PressBg = Color.FromArgb(40, 33, 20);
        public static readonly Color Green = Color.FromArgb(84, 180, 88);
        public static readonly Color Red = Color.FromArgb(229, 72, 77);
        public static readonly Color ErrText = Color.FromArgb(240, 122, 110);

        public static readonly Font Ui = new Font("Consolas", 10f);
        public static readonly Font UiBold = new Font("Consolas", 10f, FontStyle.Bold);
        public static readonly Font Title = new Font("Consolas", 11.5f, FontStyle.Bold);
        public static readonly Font Mono = new Font("Consolas", 10.5f);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        static extern int SetWindowTheme(IntPtr hwnd, string appName, string idList);

        // Dark title bar (Windows 10 2004+ uses 20, older builds 19).
        public static void DarkTitleBar(Form f)
        {
            f.HandleCreated += delegate
            {
                int on = 1;
                try { if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4); }
                catch { }
            };
        }

        public static void DarkScrollbars(Control c)
        {
            c.HandleCreated += delegate { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch { } };
        }
    }

    class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }
    }

    // Flat outlined button (or filled amber when Primary), styled like FrameDrop's.
    class FlatButton : Control
    {
        public bool Primary;
        public bool AlignLeft;
        public string Badge; // small marker drawn at the right edge
        bool hover, down;

        public FlatButton(string text, bool primary)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Text = text;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = text;
            Primary = primary;
            Font = Theme.UiBold;
            Cursor = Cursors.Hand;
            var sz = TextRenderer.MeasureText(text, Font);
            Size = new Size(sz.Width + 22, 32);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); base.OnTextChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { down = false; Invalidate(); base.OnLostFocus(e); }

        // Keyboard: Space or Enter presses the button, like a standard Button.
        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Enter || keyData == Keys.Space) return true;
            return base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && e.Modifiers == Keys.None)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                if (e.KeyCode == Keys.Space) { down = true; Invalidate(); }
                else if (Enabled) OnClick(EventArgs.Empty);
                return;
            }
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && down)
            {
                down = false; Invalidate();
                e.Handled = true;
                if (Enabled) OnClick(EventArgs.Empty);
                return;
            }
            base.OnKeyUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color fill, border, fg;
            // A disabled primary button is drawn as a plain outline, so it reads as "not yet", not as a dim amber button.
            if (Primary && Enabled)
            {
                fill = down ? Theme.AmberDown : hover ? Theme.AmberHover : Theme.Amber;
                border = fill;
                fg = Theme.Bg;
            }
            else
            {
                fill = !Enabled ? Theme.Bg : down ? Theme.PressBg : hover ? Theme.HoverBg : Theme.Bg;
                border = !Enabled ? Theme.Line : hover ? Theme.Amber : Theme.ButtonBorder;
                fg = Enabled ? Theme.ButtonText : Theme.Disabled;
            }
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, 0, 0, Width, Height);
            using (var p = new Pen(border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                        (AlignLeft ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter);
            int badgeW = string.IsNullOrEmpty(Badge) ? 0 : 24;
            var r = AlignLeft ? new Rectangle(10, 0, Width - 14 - badgeW, Height) : ClientRectangle;
            TextRenderer.DrawText(g, Text, Font, r, fg, flags);
            if (badgeW > 0)
                TextRenderer.DrawText(g, Badge, Font, new Rectangle(Width - badgeW - 6, 0, badgeW, Height),
                    Enabled ? Theme.Amber : Theme.Disabled, TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues)
                using (var p = new Pen(Primary ? Theme.Bg : Theme.Amber)) g.DrawRectangle(p, 2, 2, Width - 5, Height - 5);
        }
    }

    // Check box drawn to match the step list: an amber outline square, filled amber with a dark tick when checked.
    // Clicks, Space, focus and screen readers all come from the standard CheckBox underneath.
    class AmberCheckBox : CheckBox
    {
        const int Box = 14, Gap = 10;
        bool hover;

        public AmberCheckBox(string text)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Text = text;
            AutoSize = false;
            FlatStyle = FlatStyle.Flat;
            Font = Theme.UiBold;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            var sz = TextRenderer.MeasureText(text, Font);
            Size = new Size(Box + Gap + sz.Width + 4, Math.Max(Box, sz.Height) + 6);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Parent != null ? Parent.BackColor : Theme.Bg)) g.FillRectangle(b, ClientRectangle);
            var box = new Rectangle(0, (Height - Box) / 2, Box, Box);
            var amber = hover ? Theme.AmberHover : Theme.Amber;
            if (Checked)
            {
                using (var b = new SolidBrush(amber)) g.FillRectangle(b, box);
                var old = g.SmoothingMode;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var p = new Pen(Theme.Bg, 2f))
                    g.DrawLines(p, new[] { new Point(box.X + 3, box.Y + 7), new Point(box.X + 6, box.Y + 10), new Point(box.X + 11, box.Y + 4) });
                g.SmoothingMode = old;
            }
            else
            {
                using (var p = new Pen(amber)) g.DrawRectangle(p, box.X, box.Y, Box - 1, Box - 1);
            }
            var textRect = new Rectangle(Box + Gap, 0, Width - Box - Gap, Height);
            TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? ForeColor : Theme.Disabled,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.SingleLine);
            if (Focused && ShowFocusCues)
                using (var p = new Pen(Theme.Amber) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot })
                    g.DrawRectangle(p, Box + Gap - 3, 1, Width - Box - Gap + 2, Height - 3);
        }
    }
    // On/off switch with square edges: a square knob in a square track, amber with the knob on the right when on.
    // Clicks, Space, focus and screen readers all come from the standard CheckBox underneath.
    class SquareSwitch : CheckBox
    {
        public const int W = 44, H = 22;
        bool hover;

        public SquareSwitch(string name)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            AutoSize = false;
            Size = new Size(W + 4, H + 4);
            Cursor = Cursors.Hand;
            AccessibleName = name;
        }

        public void Hover(bool on) { hover = on; Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { Hover(true); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover(false); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Parent != null ? Parent.BackColor : Theme.Bg)) g.FillRectangle(b, ClientRectangle);
            var track = new Rectangle(2, 2, W - 1, H - 1);
            const int k = H - 8; // knob
            int kx = Checked ? track.X + W - 4 - k : track.X + 4;
            if (Checked)
            {
                using (var b = new SolidBrush(hover ? Theme.AmberHover : Theme.Amber)) g.FillRectangle(b, track.X, track.Y, W, H);
                using (var b = new SolidBrush(Theme.Bg)) g.FillRectangle(b, kx, track.Y + 4, k, k);
            }
            else
            {
                using (var p = new Pen(hover ? Theme.Amber : Theme.Muted)) g.DrawRectangle(p, track);
                using (var b = new SolidBrush(hover ? Theme.Amber : Theme.Muted)) g.FillRectangle(b, kx, track.Y + 4, k, k);
            }
            if (Focused && ShowFocusCues)
                using (var p = new Pen(Theme.Amber) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }
}
