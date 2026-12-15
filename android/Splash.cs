// The startup splash: between two strips of hazard tape, the logo builds itself on black (the bracket draws in, the amber quarter pops up, the >_ prompt
// blinks), then fades into the app, which is already loading underneath. About 1.4 seconds; a tap skips it.
using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Framenal
{
    class Splash : UserControl
    {
        static readonly Color Crimson = Color.FromRgb(204, 34, 60);
        const double End = 1.15, FadeTime = 0.3; // seconds

        readonly Panel root = new Panel();
        readonly Panel cover;
        // The logo, in the icon's own 256 x 256 units.
        readonly Rectangle top = new Rectangle { Height = 22, Fill = Ui.B(Crimson) };
        readonly Rectangle side = new Rectangle
        {
            Width = 22,
            Fill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Crimson, 0), new GradientStop(Ui.Amber, 1) }
            }
        };
        readonly Control topStripe = Stripes(VerticalAlignment.Top), bottomStripe = Stripes(VerticalAlignment.Bottom);
        readonly ScaleTransform pop = new ScaleTransform(0, 0);
        readonly TextBlock prompt, cursor;
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };

        public Splash(Control app)
        {
            Content = root;
            root.Children.Add(app);

            var quarter = new Path
            {
                Data = Geometry.Parse("M236,236 L118,236 A118,118 0 0 1 236,118 Z"), Fill = Ui.B(Ui.Amber),
                RenderTransform = pop, RenderTransformOrigin = new RelativePoint(1, 1, RelativeUnit.Relative)
            };
            prompt = Glyph(">", 148);
            cursor = Glyph("_", 180);
            var logo = new Canvas { Width = 256, Height = 256, Children = { top, side, quarter, prompt, cursor } };
            Canvas.SetLeft(top, 20); Canvas.SetTop(top, 20);
            Canvas.SetLeft(side, 20); Canvas.SetTop(side, 20);
            cover = new Panel
            {
                Background = Ui.B(Ui.Bg),
                Children =
                {
                    topStripe, bottomStripe,
                    new Viewbox { Width = 150, Height = 150, Child = logo, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                }
            };
            root.Children.Add(cover);

            cover.PointerPressed += delegate { Done(); };
            timer.Tick += delegate { Step(clock.Elapsed.TotalSeconds); };
            Step(0);
            timer.Start();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            var t = TopLevel.GetTopLevel(this);
            if (t == null || t.InsetsManager == null) return;
            var p = t.InsetsManager.SafeAreaPadding; // the stripes sit just inside the system bars
            topStripe.Margin = new Thickness(0, p.Top + 18, 0, 0);
            bottomStripe.Margin = new Thickness(0, 0, 0, p.Bottom + 18);
        }

        // A strip of slanted amber dashes, like hazard tape.
        static Control Stripes(VerticalAlignment where)
        {
            return new Border
            {
                Height = 6, VerticalAlignment = where, Margin = new Thickness(0, 36),
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute), EndPoint = new RelativePoint(20, 8, RelativeUnit.Absolute),
                    SpreadMethod = GradientSpreadMethod.Repeat,
                    GradientStops =
                    {
                        new GradientStop(Ui.Amber, 0), new GradientStop(Ui.Amber, 0.55),
                        new GradientStop(Colors.Transparent, 0.55), new GradientStop(Colors.Transparent, 1)
                    }
                }
            };
        }

        static TextBlock Glyph(string s, double left)
        {
            var t = new TextBlock { Text = s, FontFamily = Ui.Font, FontWeight = FontWeight.Bold, FontSize = 64, Foreground = Ui.B(Ui.Bg), Opacity = 0 };
            Canvas.SetLeft(t, left);
            Canvas.SetTop(t, 138);
            return t;
        }

        static double Ramp(double t, double from, double length) { return Math.Max(0, Math.Min(1, (t - from) / length)); }
        static double EaseOut(double x) { return 1 - (1 - x) * (1 - x) * (1 - x); }

        void Step(double t)
        {
            // The bracket draws in from its corner.
            top.Width = side.Height = 216 * EaseOut(Ramp(t, 0.05, 0.3));
            // The quarter pops up from the bottom-right corner, overshooting a little.
            double q = Ramp(t, 0.3, 0.25);
            pop.ScaleX = pop.ScaleY = q < 0.8 ? 1.08 * EaseOut(q / 0.8) : 1.08 - 0.08 * (q - 0.8) / 0.2;
            // Then the prompt, with a blinking cursor.
            prompt.Opacity = t >= 0.6 ? 1 : 0;
            cursor.Opacity = t >= 0.7 && (int)((t - 0.7) / 0.15) % 2 == 0 ? 1 : 0;
            cover.Opacity = 1 - Ramp(t, End, FadeTime);
            if (t >= End + FadeTime) Done();
        }

        void Done()
        {
            timer.Stop();
            root.Children.Remove(cover);
        }
    }
}
