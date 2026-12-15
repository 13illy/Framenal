// The startup splash, in the promo video's "compliance wing" style: hazard stripes, the icon flickering on, FRAMENAL,
// a crimson stamp, a deadpan status line, then a fade into the app (already loading underneath). About 2 seconds; a tap
// skips it.
using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Framenal
{
    class Splash : UserControl
    {
        static readonly Color Crimson = Color.FromRgb(196, 30, 58);
        const double End = 2.1, FadeTime = 0.3; // seconds

        readonly Panel root = new Panel();
        readonly Grid cover;
        readonly Image icon = new Image { Width = 112, Height = 112, Opacity = 0 };
        readonly TextBlock name, tagline, facts, status;
        readonly Border stamp;
        readonly ScaleTransform stampScale = new ScaleTransform(1.6, 1.6);
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        const string StatusText = "CONFIRMING SUBJECT IS SEATED... OK";

        public Splash(Control app)
        {
            Content = root;
            root.Children.Add(app);

            using (var s = typeof(Splash).Assembly.GetManifestResourceStream("icon.png"))
                if (s != null) icon.Source = new Bitmap(s);

            name = Text("FRAMENAL", Ui.Text, 40, true, 10);
            name.Opacity = 0;
            stamp = new Border
            {
                BorderBrush = Ui.B(Crimson), BorderThickness = new Thickness(3), Padding = new Thickness(14, 4),
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0), Opacity = 0,
                RenderTransform = new TransformGroup { Children = { stampScale, new RotateTransform(-2) } },
                Child = Text(MainView.AppName == "Framenal" ? "FOR ANDROID" : "SIMULATED", Crimson, 20, true, 5)
            };
            tagline = Text("The easy remote SSH terminal for your Steam Frame. Now in your pocket.", Ui.Amber, 16, false, 0);
            tagline.Margin = new Thickness(24, 18, 24, 0);
            tagline.Opacity = 0;
            facts = Text("ANDROID 7+ · PREVIEW " + AppVersion.Current + " · NO TERMUX REQUIRED", Ui.Dim, 10, false, 2);
            facts.Margin = new Thickness(0, 18, 0, 0);
            facts.Opacity = 0;
            status = Text("", Ui.Muted, 11, false, 1);
            status.Margin = new Thickness(0, 28, 0, 0);

            var middle = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { icon, new Border { Height = 22 }, name, stamp, tagline, facts, status }
            };
            var top = Bar(Text("■ FRAMENAL // MOBILE COMPLIANCE WING", Ui.Amber, 10, true, 2), Text("TEST 00/04", Ui.Dim, 10, false, 2));
            var bottom = Bar(Text("SUBJECT: YOU (SEATED)", Ui.Dim, 9, false, 2), Text("OBSERVATION IN PROGRESS", Ui.Dim, 9, false, 2));
            cover = new Grid
            {
                Background = Ui.B(Ui.Bg), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"),
                Children = { top, Stripes(), middle, Stripes(), bottom }
            };
            for (int i = 0; i < cover.Children.Count; i++) Grid.SetRow(cover.Children[i], i);
            root.Children.Add(cover);

            cover.PointerPressed += delegate { Finish(); };
            timer.Tick += delegate { Step(clock.Elapsed.TotalSeconds); };
            timer.Start();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            var t = TopLevel.GetTopLevel(this);
            if (t != null && t.InsetsManager != null)
            {
                var p = t.InsetsManager.SafeAreaPadding; // keep the text clear of the system bars
                cover.Children[0].Margin = new Thickness(16, p.Top + 14, 16, 8);
                cover.Children[4].Margin = new Thickness(16, 8, 16, p.Bottom + 14);
            }
        }

        static TextBlock Text(string s, Color c, double size, bool bold, double spacing)
        {
            return new TextBlock
            {
                Text = s, Foreground = Ui.B(c), FontFamily = Ui.Font, FontSize = size, LetterSpacing = spacing,
                FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        static Control Bar(TextBlock left, TextBlock right)
        {
            left.TextWrapping = right.TextWrapping = TextWrapping.NoWrap;
            left.TextTrimming = TextTrimming.CharacterEllipsis;
            var d = new DockPanel { Margin = new Thickness(16, 14, 16, 8) };
            DockPanel.SetDock(right, Dock.Right);
            right.Margin = new Thickness(12, 0, 0, 0);
            left.HorizontalAlignment = HorizontalAlignment.Left;
            d.Children.Add(right);
            d.Children.Add(left);
            return d;
        }

        // A strip of slanted amber dashes, like the tape on the promo's frame.
        static Control Stripes()
        {
            return new Border
            {
                Height = 6,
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

        static double Ramp(double t, double from, double length) { return Math.Max(0, Math.Min(1, (t - from) / length)); }

        void Step(double t)
        {
            // The icon flickers on like a tired fluorescent tube.
            icon.Opacity = t < 0.1 ? 0 : t < 0.16 ? 1 : t < 0.22 ? 0.15 : t < 0.27 ? 0.9 : t < 0.31 ? 0.3 : 1;
            name.Opacity = Ramp(t, 0.35, 0.2);
            double s = Ramp(t, 0.7, 0.12); // the stamp slams down
            stamp.Opacity = s;
            stampScale.ScaleX = stampScale.ScaleY = 1.6 - 0.6 * s;
            tagline.Opacity = Ramp(t, 0.95, 0.25);
            facts.Opacity = Ramp(t, 1.1, 0.25);
            int typed = (int)(StatusText.Length * Ramp(t, 1.2, 0.6));
            status.Text = StatusText.Substring(0, typed) + (typed < StatusText.Length && (int)(t * 8) % 2 == 0 ? "_" : "");
            cover.Opacity = 1 - Ramp(t, End, FadeTime);
            if (t >= End + FadeTime) Done();
        }

        void Finish() { if (clock.Elapsed.TotalSeconds < End) { timer.Stop(); cover.Opacity = 0; Done(); } }

        void Done()
        {
            timer.Stop();
            root.Children.Remove(cover);
        }
    }
}
