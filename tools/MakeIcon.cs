// Generates src\app.ico (PNG-compressed, 16/24/32/48/64/256 px) and tools\icon_preview.png.
// Design: iOS-style squircle, blue gradient, white "한" and "A" joined by two circular arrows (한↔영 switch).
// Small sizes: 24px and below show only "한"; 32px adds a small "A".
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

    // iOS 앱 아이콘 같은 초타원 (n=5)
    static GraphicsPath Squircle(float x, float y, float w, float h)
    {
        var pts = new PointF[128];
        float a = w / 2, b = h / 2, cx = x + a, cy = y + b;
        for (int i = 0; i < pts.Length; i++)
        {
            double t = i * 2 * Math.PI / pts.Length, c = Math.Cos(t), s = Math.Sin(t);
            pts[i] = new PointF(cx + (float)(a * Math.Sign(c) * Math.Pow(Math.Abs(c), 0.4)), cy + (float)(b * Math.Sign(s) * Math.Pow(Math.Abs(s), 0.4)));
        }
        var p = new GraphicsPath();
        p.AddPolygon(pts);
        return p;
    }

    // 원호 화살표: 가운데 (cx,cy), 반지름 r, start 에서 sweep 만큼, 끝에 화살촉
    static void Arrow(Graphics g, float cx, float cy, float r, float start, float sweep, float width, Color color)
    {
        using (var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Flat })
            g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, start, sweep);
        double end = (start + sweep) * Math.PI / 180, dir = end + Math.PI / 2 * Math.Sign(sweep);
        float ex = cx + (float)(r * Math.Cos(end)), ey = cy + (float)(r * Math.Sin(end)), hs = width * 1.9f;
        float tx = (float)Math.Cos(dir), ty = (float)Math.Sin(dir), nx = -ty, ny = tx;
        using (var b = new SolidBrush(color))
            g.FillPolygon(b, new[] { new PointF(ex + tx * hs, ey + ty * hs), new PointF(ex + nx * hs * 0.95f, ey + ny * hs * 0.95f), new PointF(ex - nx * hs * 0.95f, ey - ny * hs * 0.95f) });
    }

    static Bitmap Draw(int size)
    {
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            float f = size;

            using (var tile = Squircle(0, 0, f, f))
            {
                using (var bg = new LinearGradientBrush(new RectangleF(0, 0, f, f), Color.FromArgb(96, 165, 250), Color.FromArgb(37, 70, 235), 90f))
                    g.FillPath(bg, tile);
                if (size >= 48)   // 위쪽 은은한 광택
                    using (var gl = new LinearGradientBrush(new RectangleF(0, 0, f, f * 0.55f), Color.FromArgb(46, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                    using (var clip = new Region(tile)) { g.Clip = clip; g.FillRectangle(gl, 0, 0, f, f * 0.55f); g.ResetClip(); }
            }
            Color soft = Color.FromArgb(215, 255, 255, 255);

            if (size <= 24)
            {
                // 작은 크기: '한' 하나만 크게 (트레이·탐색기 작은 아이콘에서도 또렷하게)
                FillGlyph(g, "한", "Malgun Gothic", FontStyle.Bold, f / 2, f / 2 + f * 0.01f, f * 0.60f, Brushes.White);
                return bmp;
            }
            if (size <= 32)
            {
                FillGlyph(g, "한", "Malgun Gothic", FontStyle.Bold, f * 0.42f, f * 0.45f, f * 0.50f, Brushes.White);
                using (var sb = new SolidBrush(soft)) FillGlyph(g, "A", "Segoe UI", FontStyle.Bold, f * 0.76f, f * 0.74f, f * 0.28f, sb);
                return bmp;
            }

            // 큰 크기: 왼쪽 위 '한', 오른쪽 아래 'A', 둘을 잇는 두 개의 둥근 화살표 = 한↔영 전환
            FillGlyph(g, "한", "Malgun Gothic", FontStyle.Bold, f * 0.35f, f * 0.36f, f * 0.34f, Brushes.White);
            using (var sb = new SolidBrush(soft)) FillGlyph(g, "A", "Segoe UI", FontStyle.Bold, f * 0.66f, f * 0.665f, f * 0.30f, sb);
            float r = f * 0.335f, w = f * 0.045f;
            Arrow(g, f / 2, f / 2, r, -18, -54, w, Color.White);    // 오른쪽 위: '한' → 'A' 방향
            Arrow(g, f / 2, f / 2, r, 162, -54, w, soft);           // 왼쪽 아래: 'A' → '한' 방향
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
