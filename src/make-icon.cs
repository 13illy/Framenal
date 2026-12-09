// Generates Framenal.ico and logo.png: a VR headset visor with a terminal prompt on it.
// Usage: make-icon.exe <output folder> [preview.png]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
    static readonly Color Tile = Color.FromArgb(11, 11, 11);
    static readonly Color TileEdge = Color.FromArgb(46, 42, 34);
    static readonly Color Visor = Color.FromArgb(22, 19, 13);
    static readonly Color Red = Color.FromArgb(217, 58, 64);
    static readonly Color Amber = Color.FromArgb(232, 184, 74);

    static GraphicsPath RoundRect(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = r * 2;
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Headset visor: rounded rectangle with a nose-bridge notch cut into the bottom edge.
    static GraphicsPath VisorPath(bool notch)
    {
        float x0 = 28, x1 = 228, y0 = 64, y1 = 192, r = 38, d = r * 2;
        var p = new GraphicsPath();
        p.AddArc(x0, y0, d, d, 180, 90);
        p.AddArc(x1 - d, y0, d, d, 270, 90);
        p.AddArc(x1 - d, y1 - d, d, d, 0, 90);
        if (notch) p.AddArc(98, 166, 60, 52, 0, -180);
        p.AddArc(x0, y1 - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static Bitmap Render(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            g.ScaleTransform(size / 256f, size / 256f);

            // Thicker strokes at small sizes so the shape survives.
            float m = size <= 16 ? 2.2f : size <= 24 ? 1.8f : size <= 32 ? 1.45f : size <= 48 ? 1.2f : 1f;
            bool tiny = size <= 24;

            using (var tile = RoundRect(4, 4, 248, 248, 48))
            {
                using (var b = new SolidBrush(Tile)) g.FillPath(b, tile);
                if (!tiny) using (var pen = new Pen(TileEdge, 4)) g.DrawPath(pen, tile);
            }

            // Side straps
            if (!tiny)
            {
                using (var b = new SolidBrush(Red)) using (var s = RoundRect(10, 106, 30, 44, 10)) g.FillPath(b, s);
                using (var b = new SolidBrush(Amber)) using (var s = RoundRect(216, 106, 30, 44, 10)) g.FillPath(b, s);
            }

            using (var visor = VisorPath(!tiny))
            {
                using (var b = new SolidBrush(Visor)) g.FillPath(b, visor);
                using (var grad = new LinearGradientBrush(new PointF(28, 64), new PointF(228, 192), Red, Amber))
                using (var pen = new Pen(grad, 14 * m))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawPath(pen, visor);
                }
            }

            // Terminal prompt  >_
            using (var pen = new Pen(Amber, 16 * m))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                if (tiny)
                {
                    g.DrawLines(pen, new[] { new PointF(70, 96), new PointF(108, 128), new PointF(70, 160) });
                    g.DrawLine(pen, 128, 160, 180, 160);
                }
                else
                {
                    g.DrawLines(pen, new[] { new PointF(66, 100), new PointF(96, 124), new PointF(66, 148) });
                    g.DrawLine(pen, 110, 148, 146, 148);
                }
            }

            // Status light
            if (!tiny) using (var b = new SolidBrush(Red)) g.FillEllipse(b, 180, 88, 20, 20);
        }
        return bmp;
    }

    static byte[] Png(Bitmap b)
    {
        using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }

    static int Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : ".";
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

        if (args.Length > 1)
        {
            int[] show = { 256, 128, 64, 48, 32, 24, 16 };
            using (var prev = new Bitmap(680, 560))
            using (var g = Graphics.FromImage(prev))
            {
                g.Clear(Color.FromArgb(32, 32, 32));
                using (var light = new SolidBrush(Color.FromArgb(240, 240, 240))) g.FillRectangle(light, 0, 280, 680, 280);
                for (int row = 0; row < 2; row++)
                {
                    int x = 10;
                    foreach (var s in show)
                    {
                        using (var b = Render(s)) g.DrawImageUnscaled(b, x, row * 280 + 12);
                        x += s + 10;
                        
                    }
                }
                prev.Save(args[1], ImageFormat.Png);
            }
        }
        return 0;
    }
}

