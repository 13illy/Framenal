// Framenal for Android: Up/Down as one scroll wheel. Roll it with your thumb: each notch sends one Up or Down.
// Tap its top half for Up, bottom half for Down. The ridges bend like a cylinder seen from the front:
// pointing up near the top, flat in the middle, pointing down near the bottom, and they roll as you drag.
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Framenal
{
    // Directions, in the order the arrow escape codes use: Up A, Down B, Right C, Left D.
    enum Dir { None, Up, Down, Right, Left }

    class Wheel : Control
    {
        const double Notch = 18;           // drag this far for one Up/Down
        const double Spacing = Math.PI / 7; // angle between ridges on the cylinder
        readonly Action<Dir> press;
        double startY, lastY, rolled, carry;
        bool holding, dragged;

        public Wheel(Action<Dir> press)
        {
            this.press = press;
            Height = MainView.Touch;
            Focusable = false; // keeps the phone keyboard open
            Avalonia.Automation.AutomationProperties.SetName(this, L.T("Up and down wheel"));
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            e.Handled = true;
            startY = lastY = e.GetPosition(this).Y;
            carry = 0;
            holding = true;
            dragged = false;
            e.Pointer.Capture(this);
            InvalidateVisual();
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!holding) return;
            double y = e.GetPosition(this).Y, d = y - lastY;
            lastY = y;
            if (!dragged && Math.Abs(y - startY) < 6) return;
            dragged = true;
            rolled += d;
            carry += d;
            for (; carry <= -Notch; carry += Notch) press(Dir.Up);   // thumb rolls up
            for (; carry >= Notch; carry -= Notch) press(Dir.Down);
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!holding) return;
            holding = false;
            if (!dragged)
            {
                bool up = e.GetPosition(this).Y < Bounds.Height / 2;
                rolled += up ? -Notch : Notch; // turn the ridges one notch so a tap shows too
                press(up ? Dir.Up : Dir.Down);
            }
            InvalidateVisual();
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);
            holding = false;
            InvalidateVisual();
        }

        public override void Render(DrawingContext g)
        {
            var b = new Rect(Bounds.Size).Deflate(new Thickness(2, 1));
            double R = b.Height / 2, cy = b.Center.Y, corner = Math.Min(b.Width, b.Height) * 0.38; // a squircle-ish rounded square
            var shade = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Ui.Bg, 0), new GradientStop(holding ? Ui.ButtonBorder : Ui.PressBg, 0.5), new GradientStop(Ui.Bg, 1) },
            };
            g.DrawRectangle(shade, new Pen(Ui.B(holding ? Ui.Amber : Ui.ButtonBorder), 1), b, corner, corner);

            double phase = rolled / R; // the cylinder turns as far as the thumb moved along its face
            phase -= Math.Floor(phase / Spacing) * Spacing;
            double left = b.X + b.Width * 0.24, right = b.Right - b.Width * 0.24, bend = b.Height * 0.12;
            using (g.PushClip(new RoundedRect(b, corner)))
                for (double a = -Math.PI / 2 + phase; a < Math.PI / 2; a += Spacing)
                {
                    double s = -Math.Sin(a), y = cy + R * Math.Sin(a) * 0.86; // s > 0 near the top
                    var pen = new Pen(new SolidColorBrush(holding ? Ui.Amber : Ui.ButtonText, Math.Cos(a)), 1.5, lineCap: PenLineCap.Round);
                    var mid = new Point(b.Center.X, y - bend * s); // above the ends at the top (^), below at the bottom (V)
                    g.DrawLine(pen, new Point(left, y), mid);
                    g.DrawLine(pen, mid, new Point(right, y));
                }
        }
    }
}
