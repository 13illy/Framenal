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
        // The icon's own shapes (assets/icon/framenal.svg, 256 x 256 units), so the splash matches Android's launch logo.
        static readonly Color FrameTop = Color.FromRgb(196, 30, 58), Gold = Color.FromRgb(230, 181, 74);
        const string BracketPath = "M20,20 L236,20 L236,42 L42,42 L42,236 L20,236 Z";
        const string GoldPath = "M236,236 L120,236 L120.01,232.23 L120.05,229.29 L120.12,226.59 L120.21,224.05 L120.32,221.61 L120.47,219.26 L120.63,216.97 L120.83,214.74 L121.05,212.56 L121.29,210.43 L121.56,208.34 L121.86,206.28 L122.18,204.26 L122.53,202.28 L122.9,200.32 L123.3,198.39 L123.73,196.49 L124.18,194.62 L124.65,192.77 L125.15,190.95 L125.68,189.15 L126.23,187.38 L126.81,185.63 L127.41,183.9 L128.03,182.2 L128.68,180.52 L129.36,178.86 L130.06,177.22 L130.78,175.61 L131.53,174.02 L132.31,172.45 L133.1,170.9 L133.93,169.37 L134.77,167.87 L135.64,166.38 L136.54,164.92 L137.45,163.48 L138.4,162.06 L139.36,160.67 L140.35,159.29 L141.36,157.94 L142.4,156.61 L143.46,155.3 L144.54,154.02 L145.65,152.75 L146.77,151.51 L147.92,150.29 L149.1,149.1 L150.29,147.92 L151.51,146.77 L152.75,145.65 L154.02,144.54 L155.3,143.46 L156.61,142.4 L157.94,141.36 L159.29,140.35 L160.67,139.36 L162.06,138.4 L163.48,137.45 L164.92,136.54 L166.38,135.64 L167.87,134.77 L169.37,133.93 L170.9,133.1 L172.45,132.31 L174.02,131.53 L175.61,130.78 L177.22,130.06 L178.86,129.36 L180.52,128.68 L182.2,128.03 L183.9,127.41 L185.63,126.81 L187.38,126.23 L189.15,125.68 L190.95,125.15 L192.77,124.65 L194.62,124.18 L196.49,123.73 L198.39,123.3 L200.32,122.9 L202.28,122.53 L204.26,122.18 L206.28,121.86 L208.34,121.56 L210.43,121.29 L212.56,121.05 L214.74,120.83 L216.97,120.63 L219.26,120.47 L221.61,120.32 L224.05,120.21 L226.59,120.12 L229.29,120.05 L232.23,120.01 L236,120 Z";
        const string PromptPath = "F1 M153.8,194.28L153.8,187.38L173.95,180.59L173.95,180.09L153.8,173.3L153.8,166.4L181.34,177L181.34,183.68ZM186.2,205.84L186.2,199.91L213.8,199.91L213.8,205.84ZM154.16,195.21C153.85,195.33 153.51,195.29 153.23,195.1C152.96,194.91 152.8,194.6 152.8,194.28L152.8,187.38C152.8,186.95 153.07,186.57 153.48,186.43L173.63,179.64L172.95,180.59L172.95,180.09L173.63,181.04L153.48,174.25C153.07,174.11 152.8,173.73 152.8,173.3L152.8,166.4C152.8,166.07 152.96,165.76 153.23,165.58C153.51,165.39 153.85,165.35 154.16,165.47L181.7,176.07C182.09,176.21 182.34,176.58 182.34,177L182.34,183.68C182.34,184.09 182.09,184.46 181.7,184.61ZM180.98,182.74L180.34,183.68L180.34,177L180.98,177.93L153.44,167.33L154.8,166.4L154.8,173.3L154.12,172.35L174.27,179.14C174.67,179.28 174.95,179.66 174.95,180.09L174.95,180.59C174.95,181.02 174.67,181.4 174.27,181.53L154.12,188.32L154.8,187.38L154.8,194.28L153.44,193.34ZM186.2,206.84C185.65,206.84 185.2,206.39 185.2,205.84L185.2,199.91C185.2,199.35 185.65,198.91 186.2,198.91L213.8,198.91C214.35,198.91 214.8,199.35 214.8,199.91L214.8,205.84C214.8,206.39 214.35,206.84 213.8,206.84ZM213.8,204.84L212.8,205.84L212.8,199.91L213.8,200.91L186.2,200.91L187.2,199.91L187.2,205.84L186.2,204.84Z";
        static readonly Color Wire = Color.FromRgb(240, 140, 50);

        readonly Control app;
        readonly Panel root = new Panel();
        readonly Blockout blockout = new Blockout();
        readonly Viewbox logoBox;
        readonly Rectangle cursorOff = new Rectangle { Width = 32, Height = 12, Fill = new SolidColorBrush(Gold), IsVisible = false };
        readonly TranslateTransform linesMove = new TranslateTransform(), bandMove = new TranslateTransform();
        bool shown;
        int waits; // ticks spent waiting for the app's first layout
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };

        public Splash(Control app)
        {
            this.app = app;
            Content = root;
            root.Children.Add(app);

            var bracket = new Path
            {
                Data = Geometry.Parse(BracketPath),
                Fill = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 19, RelativeUnit.Absolute), EndPoint = new RelativePoint(0, 237, RelativeUnit.Absolute),
                    GradientStops = { new GradientStop(FrameTop, 0), new GradientStop(Gold, 1) }
                }
            };
            var gold = new Path { Data = Geometry.Parse(GoldPath), Fill = new SolidColorBrush(Gold) };
            var prompt = new Path { Data = Geometry.Parse(PromptPath), Fill = Ui.B(Ui.Bg) };
            Canvas.SetLeft(cursorOff, 184); Canvas.SetTop(cursorOff, 197); // covers the _ in gold while the cursor blinks off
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
                Clip = new GeometryGroup { Children = { Geometry.Parse(BracketPath), Geometry.Parse(GoldPath) } }
            };
            var logo = new Canvas { Width = 256, Height = 256, ClipToBounds = true, Children = { bracket, gold, prompt, cursorOff, fx } };
            logoBox = new Viewbox { Width = 160, Height = 160, Child = logo, Margin = new Thickness(0, 0, 0, 3), // 1.5 dp up: lines up with the launch logo
                 HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            root.Children.Add(blockout);
            root.Children.Add(logoBox);

            blockout.PointerPressed += delegate { Done(); };
            logoBox.PointerPressed += delegate { Done(); };
            timer.Tick += delegate { Step(clock.Elapsed.TotalSeconds); };
            Step(0);
            timer.Start();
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
            // Read fresh every frame: the app pads itself for the status bar, cutout and navigation bar only after its first
            // layout (and by different amounts on each phone), so a first-frame snapshot drew the wireframe off the real screen.
            var p = Panels();
            if (blockout.Panels == null)
            {
                // The clock starts once the app is laid out underneath: the first frames after launch come in a rush.
                if (p.Count > 0 || ++waits > 120) blockout.Panels = p;
                clock.Restart();
                t = 0;
            }
            else if (p.Count > 0) blockout.Panels = p;
            if (blockout.Panels != null && !shown)
            {
                shown = true; // drawn at least once by the next frame: Android's launch screen can go now
                DispatcherTimer.RunOnce(MainActivity.SplashDrawn, TimeSpan.FromMilliseconds(50));
            }
            blockout.Time = t;
            blockout.InvalidateVisual();

            // The logo starts whole, as Android's launch screen left it; only its cursor blinks.
            cursorOff.IsVisible = (int)(t / 0.25) % 2 == 1;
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
