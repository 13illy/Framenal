// The startup splash, "rendered in": on black, the app's own buttons and panels trace themselves as an orange
// wireframe blockout (with a faint mesh), the logo builds in the middle, then a scanline sweeps down and the real
// screen appears behind it. The app is already laid out underneath, so the last frame is the app itself. About 2 s;
// a tap skips it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Framenal
{
    class Splash : UserControl
    {
        static readonly Color Crimson = Color.FromRgb(204, 34, 60);
        static readonly Color Wire = Color.FromRgb(240, 140, 50);
        const double ScanFrom = 1.5, ScanTime = 0.5; // seconds

        readonly Control app;
        readonly Panel root = new Panel();
        readonly Blockout blockout = new Blockout();
        readonly Viewbox logoBox;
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
        readonly ScaleTransform pop = new ScaleTransform(0, 0);
        readonly TextBlock prompt, cursor;
        int waits; // ticks spent waiting for the app's first layout
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };

        public Splash(Control app)
        {
            this.app = app;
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
            logoBox = new Viewbox { Width = 160, Height = 160, Child = logo, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            root.Children.Add(blockout);
            root.Children.Add(logoBox);

            blockout.PointerPressed += delegate { Done(); };
            logoBox.PointerPressed += delegate { Done(); };
            timer.Tick += delegate { Step(clock.Elapsed.TotalSeconds); };
            Step(0);
            timer.Start();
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

        // Every box and button the app shows, as rectangles on this screen.
        List<Rect> Panels()
        {
            var list = new List<Rect>();
            foreach (var v in app.GetVisualDescendants().OfType<Control>())
            {
                bool label = v is TextBlock && !v.GetVisualAncestors().Any(x => x is FlatButton || x is TextBox || x is TerminalView);
                if (!(label || v is TextBox || v is FlatButton || v is TerminalView || v is Wheel || v is ToggleSwitch || v is CheckBox)) continue;
                if (!v.IsEffectivelyVisible || v.Bounds.Width < 6 || v.Bounds.Height < 6) continue;
                var m = v.TransformToVisual(this);
                if (m.HasValue) list.Add(new Rect(v.Bounds.Size).TransformToAABB(m.Value));
            }
            return list;
        }

        void Step(double t)
        {
            if (blockout.Panels == null)
            {
                // The clock starts once the app is laid out underneath: the first frames after launch come in a rush.
                var p = Panels();
                if (p.Count > 0 || ++waits > 120) blockout.Panels = p;
                clock.Restart();
                t = 0;
            }
            blockout.Time = t;
            blockout.Scan = Ramp(t, ScanFrom, ScanTime);
            blockout.InvalidateVisual();

            // The logo: the bracket draws in from its corner, the quarter pops up, then the prompt and a blinking cursor.
            top.Width = side.Height = 216 * EaseOut(Ramp(t, 0.1, 0.3));
            double q = Ramp(t, 0.35, 0.25);
            pop.ScaleX = pop.ScaleY = q < 0.8 ? 1.08 * EaseOut(q / 0.8) : 1.08 - 0.08 * (q - 0.8) / 0.2;
            prompt.Opacity = t >= 0.62 ? 1 : 0;
            cursor.Opacity = t >= 0.7 && (int)((t - 0.7) / 0.15) % 2 == 0 ? 1 : 0;
            logoBox.Opacity = 1 - Ramp(t, ScanFrom - 0.1, 0.3);
            if (t >= ScanFrom + ScanTime + 0.05) Done();
        }

        void Done()
        {
            timer.Stop();
            root.Children.Remove(blockout);
            root.Children.Remove(logoBox);
        }

        // Draws the black, the faint mesh, the panels tracing themselves, and the scanline that reveals the app.
        class Blockout : Control
        {
            public List<Rect> Panels;
            public double Time, Scan;

            public override void Render(DrawingContext ctx)
            {
                var b = Bounds;
                double scanY = b.Height * Scan;
                ctx.FillRectangle(new SolidColorBrush(Ui.Bg), new Rect(0, scanY, b.Width, Math.Max(0, b.Height - scanY)));
                ctx.FillRectangle(Brushes.Transparent, new Rect(0, 0, b.Width, scanY)); // still catches the tap that skips

                using (ctx.PushClip(new Rect(0, scanY, b.Width, Math.Max(0, b.Height - scanY))))
                {
                    // A faint mesh that sweeps down first, like an empty scene before anything is drawn.
                    var mesh = new Pen(new SolidColorBrush(Wire, 0.12), 1);
                    double meshY = b.Height * EaseOut(Ramp(Time, 0, 0.6));
                    for (double x = 0; x <= b.Width; x += 24) ctx.DrawLine(mesh, new Point(x, 0), new Point(x, meshY));
                    for (double y = 0; y <= meshY; y += 24) ctx.DrawLine(mesh, new Point(0, y), new Point(b.Width, y));

                    if (Panels != null)
                    {
                        var line = new Pen(new SolidColorBrush(Wire), 1.5);
                        var cross = new Pen(new SolidColorBrush(Wire, 0.25), 1);
                        foreach (var r in Panels)
                        {
                            // Staggered top to bottom, as if rendered in order.
                            double p = EaseOut(Ramp(Time, 0.15 + 0.7 * (r.Y / Math.Max(1, b.Height)), 0.45));
                            if (p <= 0) continue;
                            Trace(ctx, line, r, p);
                            if (p >= 1 && r.Width > 40 && r.Height > 40) // big panels get the blockout's X
                            {
                                ctx.DrawLine(cross, r.TopLeft, r.BottomRight);
                                ctx.DrawLine(cross, r.TopRight, r.BottomLeft);
                            }
                        }
                    }
                }

                if (Scan > 0 && Scan < 1)
                {
                    ctx.FillRectangle(new SolidColorBrush(Wire, 0.25), new Rect(0, scanY - 10, b.Width, 10));
                    ctx.FillRectangle(new SolidColorBrush(Wire), new Rect(0, scanY - 2, b.Width, 2));
                }
            }

            // The rectangle's outline, clockwise from the top-left, up to fraction p of the way round.
            static void Trace(DrawingContext ctx, Pen pen, Rect r, double p)
            {
                var pts = new[] { r.TopLeft, r.TopRight, r.BottomRight, r.BottomLeft, r.TopLeft };
                double left = p * 2 * (r.Width + r.Height);
                for (int i = 0; i < 4 && left > 0; i++)
                {
                    var a = pts[i];
                    var d = pts[i + 1] - a;
                    double len = Math.Abs(d.X) + Math.Abs(d.Y);
                    double f = Math.Min(1, left / len);
                    ctx.DrawLine(pen, a, a + d * f);
                    left -= len;
                }
            }
        }
    }
}
