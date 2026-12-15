// The startup splash, "rendered in": on black, the app's own buttons and panels trace themselves as an orange
// wireframe blockout (with a faint mesh), the logo builds in the middle, then each panel switches on like a CRT and
// the real screen shows through. The app is already laid out underneath, so the last frame is the app itself. About 2 s;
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
        readonly TranslateTransform linesMove = new TranslateTransform(), bandMove = new TranslateTransform();
        readonly ScaleTransform pop = new ScaleTransform(0, 0);
        readonly TextBlock prompt, cursor;
        bool shown;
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
            // Faint CRT scanlines over the logo, creeping down, and a soft bright band rolling through now and then.
            var lines = new Rectangle
            {
                Width = 256, Height = 264, RenderTransform = linesMove,
                Fill = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute), EndPoint = new RelativePoint(0, 4, RelativeUnit.Absolute),
                    SpreadMethod = GradientSpreadMethod.Repeat,
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(55, 10, 10, 10), 0), new GradientStop(Color.FromArgb(55, 10, 10, 10), 0.45),
                        new GradientStop(Colors.Transparent, 0.45), new GradientStop(Colors.Transparent, 1)
                    }
                }
            };
            var band = new Rectangle
            {
                Width = 256, Height = 48, RenderTransform = bandMove,
                Fill = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(60, 255, 236, 200), 0.5), new GradientStop(Colors.Transparent, 1) }
                }
            };
            // Both only on the logo's own shapes, not the black around them.
            var fx = new Canvas
            {
                Width = 256, Height = 256, Children = { lines, band },
                Clip = new GeometryGroup { Children = { new RectangleGeometry(new Rect(20, 20, 216, 22)), new RectangleGeometry(new Rect(20, 20, 22, 216)), quarter.Data } }
            };
            var logo = new Canvas { Width = 256, Height = 256, ClipToBounds = true, Children = { top, side, quarter, prompt, cursor, fx } };
            Canvas.SetLeft(top, 20); Canvas.SetTop(top, 20);
            Canvas.SetLeft(side, 20); Canvas.SetTop(side, 42);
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
            if (blockout.Panels != null && !shown)
            {
                shown = true; // drawn at least once by the next frame: Android's launch screen can go now
                DispatcherTimer.RunOnce(MainActivity.SplashDrawn, TimeSpan.FromMilliseconds(50));
            }
            blockout.Time = t;
            blockout.InvalidateVisual();

            // The logo starts whole, as Android's launch screen left it; only its cursor blinks.
            top.Width = 216;
            side.Height = 194; // below the top bar, so the corner isn't drawn twice
            pop.ScaleX = pop.ScaleY = 1;
            prompt.Opacity = 1;
            cursor.Opacity = (int)(t / 0.25) % 2 == 0 ? 1 : 0;
            linesMove.Y = -((t * 10) % 4);
            bandMove.Y = -48 + ((t % 1.2) / 1.2) * 352;
            logoBox.Opacity = 1 - Ramp(t, 1.0, 0.3);
            if (t >= Blockout.FadeFrom + Blockout.FadeTime) Done();
        }

        void Done()
        {
            timer.Stop();
            MainActivity.SplashDrawn();
            root.Children.Remove(blockout);
            root.Children.Remove(logoBox);
        }

        // Draws the black, the faint mesh and the panels tracing themselves; then each panel switches on like a CRT
        // (a bright line opens to full height, then flickers) and shows the real control beneath.
        class Blockout : Control
        {
            public List<Rect> Panels;
            public double Time;
            public const double FadeFrom = 1.7, FadeTime = 0.25;

            public static double TraceStart(Rect r, double height) { return 0.15 + 0.7 * (r.Y / Math.Max(1, height)); }

            public override void Render(DrawingContext ctx)
            {
                var b = Bounds;
                var panels = Panels ?? new List<Rect>();
                // Black everywhere except the parts of panels that have switched on (even-odd: those are holes).
                var black = new StreamGeometry();
                var lit = new List<Tuple<Rect, double>>(); // a switched-on part, and how dark its flicker is right now
                using (var g = black.Open())
                {
                    g.SetFillRule(FillRule.EvenOdd);
                    Box(g, new Rect(b.Size));
                    foreach (var r in panels)
                    {
                        double on = Time - TraceStart(r, b.Height) - 0.5;
                        if (on <= 0) continue;
                        double open = EaseOut(Ramp(on, 0, 0.08)); // the CRT's line opening from the middle
                        double h = Math.Max(2, r.Height * open);
                        var part = new Rect(r.X, r.Center.Y - h / 2, r.Width, h);
                        Box(g, part);
                        double f = on - 0.08; // then a few flickers
                        double dark = f < 0 ? 0 : f < 0.04 ? 0.85 : f < 0.08 ? 0 : f < 0.11 ? 0.6 : f < 0.16 ? 0 : f < 0.18 ? 0.35 : 0;
                        lit.Add(Tuple.Create(part, open < 1 ? -1 : dark));
                    }
                }
                double fade = 1 - Ramp(Time, FadeFrom, FadeTime);
                ctx.DrawGeometry(new SolidColorBrush(Ui.Bg, fade), null, black);

                using (ctx.PushGeometryClip(black))
                {
                    // A faint mesh that sweeps down first, like an empty scene before anything is drawn.
                    var mesh = new Pen(new SolidColorBrush(Wire, 0.12 * fade), 1);
                    double meshY = b.Height * EaseOut(Ramp(Time, 0, 0.6));
                    for (double x = 0; x <= b.Width; x += 24) ctx.DrawLine(mesh, new Point(x, 0), new Point(x, meshY));
                    for (double y = 0; y <= meshY; y += 24) ctx.DrawLine(mesh, new Point(0, y), new Point(b.Width, y));
                }

                foreach (var l in lit)
                {
                    if (l.Item2 < 0) // opening: dim, with scanlines, and a bright line at each edge
                    {
                        var r = l.Item1;
                        ctx.FillRectangle(new SolidColorBrush(Ui.Bg, 0.6), r);
                        var scan = new SolidColorBrush(Wire, 0.18);
                        for (double y = r.Top; y < r.Bottom; y += 3) ctx.FillRectangle(scan, new Rect(r.X, y, r.Width, 1));
                        var edge = new SolidColorBrush(Color.FromRgb(255, 214, 150), 0.9);
                        ctx.FillRectangle(edge, new Rect(r.X, r.Top, r.Width, 1.5));
                        ctx.FillRectangle(edge, new Rect(r.X, r.Bottom - 1.5, r.Width, 1.5));
                    }
                    else if (l.Item2 > 0)
                    {
                        ctx.FillRectangle(new SolidColorBrush(Ui.Bg, l.Item2), l.Item1);
                        var scan = new SolidColorBrush(Wire, 0.1);
                        for (double y = l.Item1.Top; y < l.Item1.Bottom; y += 3) ctx.FillRectangle(scan, new Rect(l.Item1.X, y, l.Item1.Width, 1));
                    }
                }

                foreach (var r in panels)
                {
                    double start = TraceStart(r, b.Height);
                    double p = EaseOut(Ramp(Time, start, 0.45));
                    double alpha = 1 - Ramp(Time, start + 0.75, 0.2); // the outline fades once the panel is on
                    if (p <= 0 || alpha <= 0) continue;
                    Trace(ctx, new Pen(new SolidColorBrush(Wire, alpha), 1.5), r, p);
                    if (p >= 1 && r.Width > 40 && r.Height > 40 && Time < start + 0.5) // big panels get the blockout's X until they switch on
                    {
                        var cross = new Pen(new SolidColorBrush(Wire, 0.25), 1);
                        ctx.DrawLine(cross, r.TopLeft, r.BottomRight);
                        ctx.DrawLine(cross, r.TopRight, r.BottomLeft);
                    }
                }
            }

            static void Box(StreamGeometryContext g, Rect r)
            {
                g.BeginFigure(r.TopLeft, true);
                g.LineTo(r.TopRight); g.LineTo(r.BottomRight); g.LineTo(r.BottomLeft);
                g.EndFigure(true);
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
