// Framenal for Android: one arrow-keys button instead of four. Hold it and a D-pad appears: drag up/down/left/right
// to press that arrow, back to the middle to press nothing, let go to close. Tap it instead and the D-pad stays open
// to tap, until you tap its middle or outside it.
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace Framenal
{
    // Directions, in the order the arrow escape codes use: Up A, Down B, Right C, Left D.
    enum Dir { None, Up, Down, Right, Left }

    class ArrowKey : Control
    {
        const double Dead = 24;   // how far to drag from where you pressed before it counts as a direction
        readonly DPad pad;
        readonly Panel overlay;   // full-screen layer the D-pad is shown on
        readonly Action<Dir> press;
        Point origin;
        Dir current;
        bool holding, dragged;

        public ArrowKey(Panel overlay, Action<Dir> press)
        {
            this.overlay = overlay;
            this.press = press;
            pad = new DPad(press, Hide);
            Height = MainView.Touch;
            Focusable = false; // keeps the phone keyboard open
            Avalonia.Automation.AutomationProperties.SetName(this, "Arrow keys");
            overlay.PointerPressed += delegate(object s, PointerPressedEventArgs e) { if (e.Source == overlay) Hide(); }; // tap outside the pad
        }

        void Show(bool tapMode)
        {
            pad.TapMode = tapMode;
            pad.Active = Dir.None;
            if (!overlay.Children.Contains(pad)) overlay.Children.Add(pad);
            overlay.IsHitTestVisible = tapMode; // in tap mode, a tap outside the pad closes it
            overlay.IsVisible = true;
            var at = this.TranslatePoint(new Point(Bounds.Width / 2, 0), overlay) ?? new Point(overlay.Bounds.Width / 2, overlay.Bounds.Height);
            Canvas.SetLeft(pad, Math.Max(0, Math.Min(overlay.Bounds.Width - DPad.Size, at.X - DPad.Size / 2)));
            Canvas.SetTop(pad, Math.Max(0, at.Y - DPad.Size - 12));
        }

        void Hide()
        {
            overlay.IsVisible = false;
            overlay.Children.Remove(pad);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            e.Handled = true;
            if (overlay.IsVisible) { Hide(); return; } // tapping the key again closes a tap-mode pad
            origin = e.GetPosition(this);
            current = Dir.None;
            holding = true;
            dragged = false;
            e.Pointer.Capture(this);
            DispatcherTimer.RunOnce(delegate { if (holding && !overlay.IsVisible) Show(false); }, TimeSpan.FromMilliseconds(250));
            InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!holding) return;
            var d = e.GetPosition(this) - origin;
            Dir dir = DPad.DirOf(d, Dead);
            if (dir != Dir.None && !dragged) { dragged = true; if (!overlay.IsVisible) Show(false); }
            if (dir == current) return;
            current = dir;
            pad.Active = dir;
            if (dir != Dir.None) press(dir); // one press per push out from the middle
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!holding) return;
            holding = false;
            bool wasHold = overlay.IsVisible;
            if (dragged || (wasHold && !pad.TapMode)) Hide();
            else Show(true); // a quick tap: leave the pad open to tap
            InvalidateVisual();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            if (holding) { holding = false; Hide(); }
        }

        // An outlined key with four little arrow keys on it, like the icon Billy picked.
        public override void Render(DrawingContext g)
        {
            var b = new Rect(Bounds.Size);
            g.DrawRectangle(Ui.B(holding ? Ui.PressBg : Ui.Bg), new Pen(Ui.B(Ui.ButtonBorder), 1), b.Deflate(0.5));
            double k = Math.Min(10, Bounds.Height / 4), gap = 2, cx = b.Width / 2, cy = b.Height / 2;
            var pen = new Pen(Ui.B(Ui.ButtonText), 1.5);
            foreach (var r in new[] {
                new Rect(cx - k / 2, cy - k - gap / 2, k, k),
                new Rect(cx - k / 2 - k - gap, cy + gap / 2, k, k), new Rect(cx - k / 2, cy + gap / 2, k, k), new Rect(cx + k / 2 + gap, cy + gap / 2, k, k) })
                g.DrawRectangle(null, pen, r, 2, 2);
        }
    }

    // The D-pad itself: four rounded arms around a middle, the active arm lit amber.
    class DPad : Control
    {
        public const double Size = 180;
        readonly Action<Dir> press;
        readonly Action close;
        Dir active;
        public bool TapMode;

        public DPad(Action<Dir> press, Action close)
        {
            this.press = press;
            this.close = close;
            Width = Height = Size;
        }

        public Dir Active { get { return active; } set { active = value; InvalidateVisual(); } }

        public static Dir DirOf(Vector d, double dead)
        {
            if (Math.Max(Math.Abs(d.X), Math.Abs(d.Y)) < dead) return Dir.None;
            if (Math.Abs(d.X) > Math.Abs(d.Y)) return d.X > 0 ? Dir.Right : Dir.Left;
            return d.Y > 0 ? Dir.Down : Dir.Up;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            e.Handled = true;
            if (!TapMode) return;
            var dir = DirOf(e.GetPosition(this) - new Point(Size / 2, Size / 2), Size / 6);
            if (dir == Dir.None) { close(); return; } // the middle closes it
            Active = dir;
            press(dir);
            DispatcherTimer.RunOnce(delegate { Active = Dir.None; }, TimeSpan.FromMilliseconds(120));
        }

        public override void Render(DrawingContext g)
        {
            double third = Size / 3, r = 10;
            g.DrawEllipse(new SolidColorBrush(Ui.Bg, 0.85), new Pen(Ui.B(Ui.LineAccent), 1), new Point(Size / 2, Size / 2), Size / 2, Size / 2);
            var arms = new[] {
                Tuple.Create(Dir.Up, new Rect(third, 6, third, third)), Tuple.Create(Dir.Down, new Rect(third, Size - third - 6, third, third)),
                Tuple.Create(Dir.Left, new Rect(6, third, third, third)), Tuple.Create(Dir.Right, new Rect(Size - third - 6, third, third, third)) };
            foreach (var a in arms)
                g.DrawRectangle(Ui.B(a.Item1 == active ? Ui.Amber : Ui.ButtonBorder), null, a.Item2, r, r);
            if (TapMode) g.DrawEllipse(null, new Pen(Ui.B(Ui.Dim), 1), new Point(Size / 2, Size / 2), 10, 10); // the middle: tap to close
        }
    }
}
