using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace GameAssist;

/// <summary>Everything the card shows. The animated numbers ease toward their targets.</summary>
sealed record Card(
    float? Fps, float Low1, float FrameMs, string? FpsError, IReadOnlyList<float> History,
    HardwareReading Hw, float CpuBar, float GpuBar, float VramBar, float RamBar,
    bool ShowFps, bool ShowCpu, bool ShowGpu, bool ShowRam, bool Moving);

static class Renderer
{
    const int Width = 232, Pad = 14, RowHeight = 29;

    static readonly Color Dim = Color.FromArgb(150, 160, 180);
    static readonly Color Cyan = Color.FromArgb(70, 210, 255);
    static readonly Color Violet = Color.FromArgb(165, 120, 255);
    static readonly Color Green = Color.FromArgb(80, 245, 150);
    static readonly Color Amber = Color.FromArgb(255, 195, 70);
    static readonly Color Red = Color.FromArgb(255, 85, 95);

    static Color FpsColor(float fps) => fps >= 60 ? Green : fps >= 30 ? Amber : Red;
    static Color TempColor(float? t) => t >= 85 ? Red : t >= 70 ? Amber : Color.White;

    public static Bitmap Draw(Card c, float scale)
    {
        var rows = (c.ShowCpu ? 1 : 0) + (c.ShowGpu ? 2 : 0) + (c.ShowRam ? 1 : 0);
        var height = Pad + (c.ShowFps ? 84 : 0) + rows * RowHeight + (c.Moving ? 18 : 0) + 6;

        var bitmap = new Bitmap((int)(Width * scale), (int)(height * scale), PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType breaks on transparency
        g.ScaleTransform(scale, scale);

        using var big = Font("Segoe UI", 34, FontStyle.Bold);
        using var bold = Font("Segoe UI Semibold", 12);
        using var small = Font("Segoe UI", 11);

        var box = new RectangleF(1, 1, Width - 2, height - 2);
        using (var shape = Rounded(box, 14))
        using (var fill = new LinearGradientBrush(box, Color.FromArgb(235, 24, 28, 44), Color.FromArgb(225, 10, 12, 20), 70f))
        using (var edge = new LinearGradientBrush(box, c.Moving ? Cyan : Color.FromArgb(170, Cyan), Color.FromArgb(110, Violet), 30f))
        using (var pen = new Pen(edge, c.Moving ? 2f : 1.2f))
        {
            g.FillPath(fill, shape);
            g.DrawPath(pen, shape);
        }

        float y = Pad;
        if (c.ShowFps)
        {
            var color = c.Fps is float f ? FpsColor(f) : Dim;
            Glow(g, c.Fps?.ToString("0") ?? "--", big, color, new PointF(Pad - 5, y - 10), scale);
            Right(g, "1% LOW  " + (c.Fps == null ? "--" : c.Low1.ToString("0")), bold, Color.White, y);
            Right(g, c.Fps == null ? "FPS" : c.FrameMs.ToString("0.0") + " ms", small, Dim, y + 18);
            var graph = new RectangleF(Pad, y + 42, Width - 2 * Pad, 32);
            if (c.FpsError != null) Text(g, c.FpsError, small, Amber, graph);
            else Graph(g, c.History, graph, color);
            y += 84;
        }

        var hw = c.Hw;
        if (c.ShowCpu)
            Row("CPU", c.CpuBar, Cyan, Part(hw.CpuLoad, "0", "%"), Part(hw.CpuTemp, "0", "°C"), hw.CpuTemp, "");
        if (c.ShowGpu)
        {
            Row("GPU", c.GpuBar, Violet, Part(hw.GpuLoad, "0", "%"), Part(hw.GpuTemp, "0", "°C"), hw.GpuTemp,
                Part(hw.GpuPower, "0", " W"));
            Row("VRAM", c.VramBar, Violet, Part(hw.VramUsed, "0.0", "") + Part(hw.VramTotal, " / 0", " GB"), "", null, "");
        }
        if (c.ShowRam)
            Row("RAM", c.RamBar, Cyan, Part(hw.RamUsed, "0.0", "") + Part(hw.RamTotal, " / 0", " GB"), "", null, "");
        if (c.Moving) Text(g, "Drag me, then Ctrl+Shift+F11", small, Cyan, new RectangleF(Pad, y, Width - Pad, 18));
        return bitmap;

        void Row(string label, float fraction, Color accent, string value, string temp, float? degrees, string extra)
        {
            Text(g, label, bold, Dim, new RectangleF(Pad, y, 60, 18));
            // Laid out from the right edge: power, temperature, then load.
            var x = (float)(Width - Pad);
            foreach (var (text, color) in new[] { (extra, Dim), (temp, TempColor(degrees)), (value, Color.White) })
            {
                if (text == "") continue;
                x -= g.MeasureString(text, bold).Width;
                using var brush = new SolidBrush(color);
                g.DrawString(text, bold, brush, x, y);
                x -= 6;
            }

            var track = new RectangleF(Pad, y + 20, Width - 2 * Pad, 4);
            using (var shape = Rounded(track, 2))
            using (var back = new SolidBrush(Color.FromArgb(35, 255, 255, 255)))
                g.FillPath(back, shape);
            var filled = track with { Width = track.Width * Math.Clamp(fraction, 0, 1) };
            if (filled.Width >= 4)
            {
                var tip = degrees >= 70 ? TempColor(degrees) : Color.White;
                using var shape = Rounded(filled, 2);
                using var brush = new LinearGradientBrush(track, accent, tip, 0f);
                brush.InterpolationColors = new ColorBlend { Colors = [accent, accent, tip], Positions = [0, 0.7f, 1] };
                g.FillPath(brush, shape);
            }
            y += RowHeight;
        }
    }

    static string Part(float? v, string format, string unit) => v is float f ? f.ToString(format) + unit : "";

    static Font Font(string family, float pixels, FontStyle style = FontStyle.Regular) =>
        new(family, pixels, style, GraphicsUnit.Pixel);

    static void Text(Graphics g, string text, Font font, Color color, RectangleF area)
    {
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, area);
    }

    static void Right(Graphics g, string text, Font font, Color color, float y)
    {
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, Width - Pad - g.MeasureString(text, font).Width, y);
    }

    /// <summary>Text with a soft halo made of widening translucent outlines.</summary>
    static void Glow(Graphics g, string text, Font font, Color color, PointF at, float scale)
    {
        using var path = new GraphicsPath();
        path.AddString(text, font.FontFamily, (int)font.Style, font.Size, at, StringFormat.GenericDefault);
        for (var width = 9; width >= 3; width -= 3)
        {
            using var halo = new Pen(Color.FromArgb(22, color), width) { LineJoin = LineJoin.Round };
            g.DrawPath(halo, path);
        }
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    static void Graph(Graphics g, IReadOnlyList<float> history, RectangleF area, Color color)
    {
        if (history.Count < 2) return;
        var top = Math.Max(1, history.Max() * 1.15f);
        var step = area.Width / 59; // 60 samples, newest on the right
        var points = history.Select((v, i) =>
            new PointF(area.Right - (history.Count - 1 - i) * step, area.Bottom - v / top * area.Height)).ToArray();

        using (var under = new GraphicsPath())
        using (var fade = new LinearGradientBrush(area, Color.FromArgb(90, color), Color.FromArgb(0, color), 90f))
        {
            under.AddLines(points);
            under.AddLine(points[^1], new PointF(points[^1].X, area.Bottom));
            under.AddLine(new PointF(points[^1].X, area.Bottom), new PointF(points[0].X, area.Bottom));
            g.FillPath(fade, under);
        }
        using var line = new Pen(color, 1.6f) { LineJoin = LineJoin.Round };
        g.DrawLines(line, points);
        using var dot = new SolidBrush(Color.White);
        g.FillEllipse(dot, points[^1].X - 2.5f, points[^1].Y - 2.5f, 5, 5);
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>Draws a card with made-up numbers; pass a path to look at it.</summary>
    public static void SelfTest(string? previewPath)
    {
        var history = Enumerable.Range(0, 60).Select(i => 140 + 12 * MathF.Sin(i / 4f) - (i == 40 ? 60 : 0)).ToList();
        var card = new Card(144, 98, 6.9f, null, history, new HardwareReading(24, 58, 81, 73, 234, 9.2f, 16, 25.4f, 64),
            0.24f, 0.81f, 0.58f, 0.40f, true, true, true, true, false);

        using var full = Draw(card, 2);
        using var broken = Draw(card with { Fps = null, FpsError = "run as admin", History = [], Hw = new() }, 1);
        using var empty = Draw(card with { ShowFps = false, ShowCpu = false, ShowGpu = false, ShowRam = false }, 1);
        if (full.Height <= empty.Height * 2 || full.GetPixel(0, 0).A != 0) throw new Exception("self-test failed: card");
        if (previewPath != null) full.Save(previewPath, ImageFormat.Png);
    }
}
