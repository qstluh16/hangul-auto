// Generates src\app.ico (PNG-compressed, 16/24/32/48/64/256 px) and tools\icon_preview.png.
// Design: blue rounded tile with a white keycap showing both legends ("A" and "가"), like a Korean keyboard key.
// Small sizes (<= 32px) use a simplified tile with just "가" so it stays crisp.
// Build & run: see build.bat (only runs when src\app.ico is missing).
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeIcon
{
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

    static void FillGlyph(Graphics g, string text, string font, FontStyle style, float cx, float cy, float height, Brush brush)
    {
        using (var ff = new FontFamily(font))
        using (var path = new GraphicsPath())
        {
            path.AddString(text, ff, (int)style, 100f, PointF.Empty, StringFormat.GenericTypographic);
            RectangleF bb = path.GetBounds();
            float s = height / bb.Height;
            using (var m = new Matrix())
            {
                m.Translate(cx - (bb.X + bb.Width / 2) * s, cy - (bb.Y + bb.Height / 2) * s);
                m.Scale(s, s);
                path.Transform(m);
            }
            g.FillPath(brush, path);
        }
    }

    static Bitmap Draw(int size)
    {
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float f = size;

            using (var tile = RoundRect(0, 0, f - 0.5f, f - 0.5f, f * 0.22f))
            using (var bg = new LinearGradientBrush(new RectangleF(0, 0, f, f), Color.FromArgb(79, 140, 255), Color.FromArgb(29, 78, 216), 90f))
                g.FillPath(bg, tile);

            if (size <= 32)
            {
                FillGlyph(g, "가", "Malgun Gothic", FontStyle.Bold, f / 2, f / 2, f * 0.58f, Brushes.White);
                return bmp;
            }

            float kx = f * 0.15f, ky = f * 0.13f, kw = f * 0.70f, kh = f * 0.68f, kr = f * 0.11f;
            using (var side = RoundRect(kx, ky + f * 0.05f, kw, kh, kr))
            using (var sb = new SolidBrush(Color.FromArgb(110, 15, 30, 90)))
                g.FillPath(sb, side);
            using (var top = RoundRect(kx, ky, kw, kh, kr))
            using (var tb = new LinearGradientBrush(new RectangleF(kx, ky, kw, kh), Color.White, Color.FromArgb(226, 234, 252), 90f))
                g.FillPath(tb, top);

            using (var slate = new SolidBrush(Color.FromArgb(100, 116, 139)))
                FillGlyph(g, "A", "Segoe UI", FontStyle.Bold, kx + kw * 0.30f, ky + kh * 0.30f, kh * 0.30f, slate);
            using (var blue = new SolidBrush(Color.FromArgb(37, 99, 235)))
                FillGlyph(g, "가", "Malgun Gothic", FontStyle.Bold, kx + kw * 0.64f, ky + kh * 0.64f, kh * 0.44f, blue);
        }
        return bmp;
    }

    static void Main(string[] args)
    {
        string ico = args.Length > 0 ? args[0] : "app.ico";
        string preview = args.Length > 1 ? args[1] : null;
        int[] sizes = { 16, 24, 32, 48, 64, 256 };
        var pngs = new List<byte[]>();
        foreach (int s in sizes)
        {
            using (Bitmap b = Draw(s))
            using (var ms = new MemoryStream())
            {
                b.Save(ms, ImageFormat.Png);
                pngs.Add(ms.ToArray());
                if (s == 256 && preview != null) b.Save(preview, ImageFormat.Png);
            }
        }
        using (var w = new BinaryWriter(File.Create(ico)))
        {
            w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte dim = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                w.Write((ushort)1); w.Write((ushort)32); w.Write((uint)pngs[i].Length); w.Write((uint)offset);
                offset += pngs[i].Length;
            }
            foreach (byte[] p in pngs) w.Write(p);
        }
        Console.WriteLine("wrote " + ico);
    }
}
