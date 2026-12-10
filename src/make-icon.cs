// Generates Framenal.ico and logo.png: a thin frame corner (crimson fading to amber, after FrameDrop)
// with a squircle lens tucked into the opposite corner and a ">_" prompt cut through it.
// The background is transparent. At small sizes the frame moves out to the edge and the lens and
// prompt grow, so the prompt stays readable down to 16 px.
// Usage: make-icon.exe <output folder> [preview.png] [--export <folder>]
//   --export writes framenal.svg and framenal-<size>.png (16..1024) for the website and Linux.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;

static class MakeIcon
{
    static readonly Color Crimson = Color.FromArgb(0xc4, 0x1e, 0x3a);
    static readonly Color Amber = Color.FromArgb(0xe6, 0xb5, 0x4a);
    const float Squircle = 2.4f;   // lens curve: 2 = circle, higher = squarer

    // Layout in a 256 box. a = frame's outer edge, e = lens's outer corner, t = frame thickness,
    // r = lens radius, ps = prompt scale, pw = prompt stroke.
    struct Layout { public float a, e, t, r, ps, pw; public bool grid16; }

    static Layout For(int size)
    {
        if (size <= 16) return new Layout { a = 0, e = 256, t = 32, r = 200, ps = 1.62f, pw = 26, grid16 = true };
        if (size <= 24) return new Layout { a = 0, e = 256, t = 32, r = 196, ps = 1.48f, pw = 25 };
        if (size <= 32) return new Layout { a = 8, e = 248, t = 24, r = 184, ps = 1.32f, pw = 21 };
        if (size <= 48) return new Layout { a = 16, e = 240, t = 24, r = 160, ps = 1.08f, pw = 17 };
        return new Layout { a = 20, e = 236, t = 22, r = 140, ps = 0.78f, pw = 12 };
    }

    static PointF[] LensPoints(Layout L)
    {
        var pts = new List<PointF>();
        pts.Add(new PointF(L.e, L.e));
        const int N = 96;
        for (int i = 0; i <= N; i++)
        {
            double t = Math.PI / 2 * i / N, c = Math.Cos(t), s = Math.Sin(t);
            pts.Add(new PointF(L.e - (float)(Math.Pow(c, 2.0 / Squircle) * L.r), L.e - (float)(Math.Pow(s, 2.0 / Squircle) * L.r)));
        }
        return pts.ToArray();
    }

    static PointF[] FramePoints(Layout L)
    {
        float a = L.a, b = L.e, t = L.t;
        return new[] { new PointF(a, a), new PointF(b, a), new PointF(b, a + t), new PointF(a + t, a + t), new PointF(a + t, b), new PointF(a, b) };
    }

    // ">" and "_" centred in the lens's visual middle.
    static void PromptLines(Layout L, out PointF[] chevron, out PointF[] bar)
    {
        if (L.grid16)
        {
            // Hand-placed on the 16 px grid (1 px = 16 units) so the prompt stays crisp.
            chevron = new[] { new PointF(6.1f * 16, 6.6f * 16), new PointF(8.6f * 16, 9f * 16), new PointF(6.1f * 16, 11.4f * 16) };
            bar = new[] { new PointF(10.4f * 16, 11.5f * 16), new PointF(13.1f * 16, 11.5f * 16) };
            return;
        }
        float s = L.ps, w = 70 * s, h = 44 * s;
        float cx = L.e - L.r * 0.45f, cy = L.e - L.r * 0.42f;
        float x = cx - w / 2, y = cy - h / 2;
        chevron = new[] { new PointF(x, y), new PointF(x + 26 * s, y + 22 * s), new PointF(x, y + 44 * s) };
        bar = new[] { new PointF(x + 38 * s, y + 44 * s), new PointF(x + 70 * s, y + 44 * s) };
    }

    public static Bitmap Render(int size)
    {
        var L = For(size);
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.ScaleTransform(size / 256f, size / 256f);

            using (var frame = new GraphicsPath())
            using (var fb = new LinearGradientBrush(new PointF(0, L.a - 1), new PointF(0, L.e + 1), Crimson, Amber))
            {
                frame.AddPolygon(FramePoints(L));
                g.FillPath(fb, frame);
            }

            using (var lens = new GraphicsPath())
            using (var prompt = new GraphicsPath())
            using (var pen = new Pen(Color.Black, L.pw))
            {
                lens.AddPolygon(LensPoints(L));
                PointF[] chevron, bar;
                PromptLines(L, out chevron, out bar);
                prompt.AddLines(chevron);
                prompt.StartFigure();
                prompt.AddLine(bar[0], bar[1]);
                pen.StartCap = pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                prompt.Widen(pen);
                using (var rg = new Region(lens))
                using (var b = new SolidBrush(Amber))
                {
                    rg.Exclude(prompt);
                    g.FillRegion(b, rg);
                }
            }
        }
        return bmp;
    }

    static string hex(Color c) { return "#" + c.R.ToString("x2") + c.G.ToString("x2") + c.B.ToString("x2"); }
    static string F(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
    static string Pts(PointF[] p)
    {
        var sb = new StringBuilder();
        foreach (var q in p) sb.Append(F(q.X)).Append(',').Append(F(q.Y)).Append(' ');
        return sb.ToString().TrimEnd();
    }

    // Large-size layout as a standalone SVG (transparent background).
    static string Svg()
    {
        var L = For(256);
        PointF[] chevron, bar;
        PromptLines(L, out chevron, out bar);
        var sb = new StringBuilder();
        sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 256 256\" width=\"256\" height=\"256\">");
        sb.AppendLine("  <title>Framenal</title>");
        sb.AppendLine("  <defs>");
        sb.AppendLine("    <linearGradient id=\"frame\" gradientUnits=\"userSpaceOnUse\" x1=\"0\" y1=\"" + F(L.a - 1) + "\" x2=\"0\" y2=\"" + F(L.e + 1) + "\">");
        sb.AppendLine("      <stop offset=\"0\" stop-color=\"" + hex(Crimson) + "\"/><stop offset=\"1\" stop-color=\"" + hex(Amber) + "\"/>");
        sb.AppendLine("    </linearGradient>");
        sb.AppendLine("    <mask id=\"prompt\" maskUnits=\"userSpaceOnUse\" x=\"0\" y=\"0\" width=\"256\" height=\"256\">");
        sb.AppendLine("      <rect width=\"256\" height=\"256\" fill=\"#fff\"/>");
        sb.AppendLine("      <g fill=\"none\" stroke=\"#000\" stroke-width=\"" + F(L.pw) + "\" stroke-linecap=\"round\" stroke-linejoin=\"round\">");
        sb.AppendLine("        <polyline points=\"" + Pts(chevron) + "\"/>");
        sb.AppendLine("        <line x1=\"" + F(bar[0].X) + "\" y1=\"" + F(bar[0].Y) + "\" x2=\"" + F(bar[1].X) + "\" y2=\"" + F(bar[1].Y) + "\"/>");
        sb.AppendLine("      </g>");
        sb.AppendLine("    </mask>");
        sb.AppendLine("  </defs>");
        sb.AppendLine("  <polygon fill=\"url(#frame)\" points=\"" + Pts(FramePoints(L)) + "\"/>");
        sb.AppendLine("  <polygon fill=\"" + hex(Amber) + "\" mask=\"url(#prompt)\" points=\"" + Pts(LensPoints(L)) + "\"/>");
        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    static byte[] Png(Bitmap b)
    {
        using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }

    static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : ".";
        string preview = null, export = null;
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--export" && i + 1 < args.Length) export = args[++i];
            else preview = args[i];
        }

        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
        var pngs = new List<byte[]>();
        foreach (var s in sizes) using (var b = Render(s)) pngs.Add(Png(b));

        using (var fs = File.Create(Path.Combine(outDir, "Framenal.ico")))
        using (var w = new BinaryWriter(fs))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(pngs[i].Length); w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
        }
        using (var b = Render(256)) b.Save(Path.Combine(outDir, "logo.png"), ImageFormat.Png);

        if (export != null)
        {
            Directory.CreateDirectory(export);
            foreach (var s in new[] { 16, 24, 32, 48, 64, 128, 256, 512, 1024 })
                using (var b = Render(s)) b.Save(Path.Combine(export, "framenal-" + s + ".png"), ImageFormat.Png);
            File.WriteAllText(Path.Combine(export, "framenal.svg"), Svg(), new UTF8Encoding(false));
        }

        if (preview != null)
        {
            // Dark and light halves; each shows 128..16 px, then 32/24/16 px blown up 4x to judge pixels.
            int[] show = { 128, 64, 48, 32, 24, 16 };
            using (var prev = new Bitmap(760, 400))
            using (var g = Graphics.FromImage(prev))
            {
                g.Clear(Color.FromArgb(24, 24, 24));
                using (var light = new SolidBrush(Color.FromArgb(245, 245, 245))) g.FillRectangle(light, 0, 200, 760, 200);
                for (int row = 0; row < 2; row++)
                {
                    int x = 12, y = row * 200;
                    foreach (var s in show)
                    {
                        using (var b = Render(s)) g.DrawImageUnscaled(b, x, y + (200 - s) / 2);
                        x += s + 12;
                    }
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    foreach (var s in new[] { 32, 24, 16 })
                    {
                        using (var b = Render(s)) g.DrawImage(b, new Rectangle(x, y + (200 - s * 4) / 2, s * 4, s * 4));
                        x += s * 4 + 10;
                    }
                    g.InterpolationMode = InterpolationMode.Default;
                    g.PixelOffsetMode = PixelOffsetMode.Default;
                }
                prev.Save(preview, ImageFormat.Png);
            }
        }
        return 0;
    }
}
