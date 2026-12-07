using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace GameAssist;

enum OverlayLayout { Full, Strip, Mini, FpsOnly }

/// <summary>Everything the card shows. Roll and Wipe are animation progress, 1 when finished.</summary>
sealed record Card(
    float? Fps, float Low1, float FrameMs, string? Error, HardwareReading Hw,
    float CpuBar, float GpuBar, float VramBar, float RamBar,
    bool ShowFps, bool ShowCpu, bool ShowGpu, bool ShowRam, bool Moving,
    OverlayLayout Layout = OverlayLayout.Full, float Opacity = 0.65f, bool Low = false,
    string Previous = "", float Roll = 1, float Wipe = 1);

static class Renderer
{
    const int Width = 240, Pad = 14, RowHeight = 34;
    const float HotPanel = 0.8f; // the low-FPS warning must not wash out

    static readonly Graphics Measure = Graphics.FromImage(new Bitmap(1, 1));

    public static Bitmap Draw(Card c, float scale) =>
        c.Moving ? MoveCard(c, scale)
        : c.Layout != OverlayLayout.Full ? Compact(c, scale)
        : c.Low && c.ShowFps ? LowCard(c, scale)
        : FullCard(c, scale);

    static Bitmap FullCard(Card c, float scale)
    {
        var broken = c.Fps == null && c.Error != null;
        var fpsHeight = !c.ShowFps ? 0 : broken ? 82 : c.Error != null ? 124 : 94;
        var rows = (c.ShowCpu ? 1 : 0) + (c.ShowGpu ? 2 : 0) + (c.ShowRam ? 1 : 0);
        var height = 12 + fpsHeight + rows * RowHeight + 8;
        var (bitmap, g) = Canvas(Width, height, scale);
        using var _ = g;
        Fill(g, Panel(c), new RectangleF(0, 0, Width, height + 1));

        float y = 12;
        if (c.ShowFps)
        {
            if (broken)
            {
                var end = Number(g, "NO FPS", 40, Theme.Paper, Pad, y + 4);
                Number(g, ".", 40, Theme.Orange, end, y + 4);
                Wrapped(g, c.Error!, new RectangleF(Pad, y + 48, Width - 2 * Pad, 30), Theme.Label);
            }
            else
            {
                Small(g, "FPS", Pad, y, Theme.Label);
                SmallRight(g, "1% LOW " + (c.Fps == null ? "--" : c.Low1.ToString("0")), Width - Pad, y, Theme.Label);
                Fps(g, c, 66, Pad, y + 20, Theme.Paper, Theme.Orange, true);
                if (c.Fps != null) SmallRight(g, c.FrameMs.ToString("0.0") + " MS", Width - Pad, y + 73, Theme.Label);
                if (c.Error != null) Wrapped(g, c.Error, new RectangleF(Pad, y + 94, Width - 2 * Pad, 30), Theme.Orange);
            }
            y += fpsHeight;
        }

        var hw = c.Hw;
        if (c.ShowCpu)
            Row("CPU", Join(Part(hw.CpuLoad, "0", "%"), Part(hw.CpuTemp, "0", "°")), c.CpuBar, hw.CpuTemp >= 70);
        if (c.ShowGpu)
        {
            Row("GPU", Join(Part(hw.GpuLoad, "0", "%"), Part(hw.GpuTemp, "0", "°"), Part(hw.GpuPower, "0", "W")),
                c.GpuBar, hw.GpuTemp >= 70);
            Row("VRAM", Join(Part(hw.VramUsed, "0.0", ""), Part(hw.VramTotal, "0", "")), c.VramBar, false);
        }
        if (c.ShowRam)
            Row("RAM", Join(Part(hw.RamUsed, "0.0", ""), Part(hw.RamTotal, "0", "")), c.RamBar, false);
        return bitmap;

        void Row(string label, string value, float fraction, bool hot)
        {
            var color = hot ? Theme.Orange : Theme.Paper;
            Fill(g, Color.FromArgb(56, Theme.Paper), new RectangleF(Pad, y, Width - 2 * Pad, 1));
            Small(g, label, Pad, y + 10, Theme.Label);
            Number(g, value, 17, color, Width - Pad - Advance(value, 17), y + 8, true);
            Fill(g, color, new RectangleF(Pad, y + 28, (Width - 2 * Pad) * Math.Clamp(fraction, 0, 1), 3));
            y += RowHeight;
        }
    }

    /// <summary>The full card turns into an orange warning while FPS is low.</summary>
    static Bitmap LowCard(Card c, float scale)
    {
        var (bitmap, g) = Canvas(Width, 142, scale);
        using var _ = g;
        Fill(g, Panel(c), new RectangleF(0, 0, Width, 143));

        Small(g, "FPS · DROPPING", Pad, 12, Theme.Black);
        SmallRight(g, "1% LOW " + c.Low1.ToString("0"), Width - Pad, 12, Theme.Black);
        Fps(g, c, 66, Pad, 32, Theme.Black, Theme.Black, false);

        if (c.Wipe < 1) // sweeps in from the left, then leaves to the right
        {
            var full = Width * 0.6f;
            var part = Ease(Math.Clamp(c.Wipe < 0.5f ? c.Wipe * 2 : (1 - c.Wipe) * 2, 0, 1));
            Fill(g, Theme.Black, new RectangleF(c.Wipe < 0.5f ? Pad : Pad + full * (1 - part), 30, full * part, 70));
        }

        Fill(g, Theme.Black, new RectangleF(Pad, 106, Width - 2 * Pad, 2));
        if (c.ShowCpu) Number(g, "CPU " + Reading(c.Hw.CpuTemp, c.Hw.CpuLoad), 20, Theme.Black, Pad, 116);
        var gpu = "GPU " + Reading(c.Hw.GpuTemp, c.Hw.GpuLoad);
        if (c.ShowGpu) Number(g, gpu, 20, Theme.Black, Width - Pad - Advance(gpu, 20), 116);
        return bitmap;
    }

    static Bitmap MoveCard(Card c, float scale)
    {
        var (bitmap, g) = Canvas(Width, 82, scale);
        using var _ = g;
        Fill(g, Color.FromArgb((int)(255 * c.Opacity), Theme.Black), new RectangleF(0, 0, Width, 83));
        using (var border = new Pen(Theme.Orange, 2) { DashPattern = [4, 3] })
            g.DrawRectangle(border, 1, 1, Width - 2, 80);

        using (var path = new GraphicsPath())
        using (var outline = new Pen(Theme.Paper, 1.2f) { LineJoin = LineJoin.Round })
        {
            path.AddString("DRAG ME.", Theme.Display, 0, 38, new PointF(Pad, 4), StringFormat.GenericTypographic);
            g.DrawPath(outline, path);
        }
        Small(g, "CTRL+SHIFT+F11 TO DROP", Pad, 58, Theme.Orange);
        return bitmap;
    }

    /// <summary>Strip, mini and FPS-only layouts, plus a line below them when something failed.</summary>
    static Bitmap Compact(Card c, float scale)
    {
        var hw = c.Hw;
        var fg = c.Low ? Theme.Black : Theme.Paper;
        var label = c.Low ? Theme.Black : Theme.Label;
        var dot = c.Low ? Theme.Black : Theme.Orange;
        var digits = c.Fps?.ToString("0") ?? "--";

        var stats = new List<(string Name, string Value, bool Hot)>();
        if (c.ShowCpu) stats.Add(("CPU", Reading(hw.CpuTemp, hw.CpuLoad), hw.CpuTemp >= 70));
        if (c.ShowGpu) stats.Add(("GPU", Reading(hw.GpuTemp, hw.GpuLoad), hw.GpuTemp >= 70));
        if (c.Layout == OverlayLayout.Strip)
        {
            if (c.ShowGpu) stats.Add(("VRAM", hw.VramUsed?.ToString("0.0") ?? "--", false));
            if (c.ShowRam) stats.Add(("RAM", hw.RamUsed?.ToString("0.0") ?? "--", false));
        }

        float width, height;
        switch (c.Layout)
        {
            case OverlayLayout.Strip:
                width = c.ShowFps ? 10 + FpsWidth(digits, 24) + 10 : 1;
                foreach (var s in stats) width += StatWidth(s.Name, s.Value);
                width += 3;
                height = 34;
                break;
            case OverlayLayout.Mini:
                width = Math.Max(112, c.ShowFps ? 20 + FpsWidth(digits, 40) : 0);
                height = (c.ShowFps ? 50 : 6) + (stats.Count > 0 ? 24 : 0);
                break;
            default:
                width = 16 + FpsWidth(digits, 22);
                height = 32;
                break;
        }

        var errorWidth = c.Error == null ? 0 : Math.Min(320, SmallWidth(c.Error) + 20);
        var (bitmap, g) = Canvas((int)MathF.Ceiling(Math.Max(width, errorWidth)),
            (int)height + (c.Error == null ? 0 : 20), scale);
        using var _ = g;
        Fill(g, Panel(c), new RectangleF(0, 0, width, height));
        var shadow = !c.Low;

        if (c.Layout == OverlayLayout.Strip)
        {
            float x = 10;
            if (c.ShowFps)
            {
                Fps(g, c, 24, x, 7, fg, dot, shadow);
                x += FpsWidth(digits, 24) + 10;
            }
            foreach (var (name, value, hot) in stats)
            {
                Fill(g, Color.FromArgb(64, fg), new RectangleF(x, 7, 1, 20));
                Small(g, name, x + 8, 10, label, shadow);
                Number(g, value, 16, hot && !c.Low ? Theme.Orange : fg, x + 12 + SmallWidth(name), 10, shadow);
                x += StatWidth(name, value);
            }
        }
        else if (c.Layout == OverlayLayout.Mini)
        {
            if (c.ShowFps) Fps(g, c, 40, 10, 8, fg, dot, shadow);
            if (stats.Count > 0)
            {
                var y = c.ShowFps ? 50f : 6f;
                Fill(g, Color.FromArgb(64, fg), new RectangleF(10, y, width - 20, 1));
                var texts = stats.Select(s => s.Name[..1] + " " + s.Value).ToList();
                Small(g, texts[0], 10, y + 6, label, shadow);
                if (texts.Count > 1) SmallRight(g, texts[1], width - 10, y + 6, label, shadow);
            }
        }
        else Fps(g, c, 22, 8, 7, fg, dot, shadow);

        if (c.Error != null)
        {
            Fill(g, Color.FromArgb((int)(255 * c.Opacity), Theme.Black), new RectangleF(0, height + 2, errorWidth, 18));
            Wrapped(g, c.Error, new RectangleF(6, height + 4, errorWidth - 6, 15), Theme.Orange);
        }
        return bitmap;

        static float StatWidth(string name, string value) => 8 + SmallWidth(name) + 4 + Advance(value, 16) + 8;
    }

    static Color Panel(Card c) => c.Low
        ? Color.FromArgb((int)(255 * Math.Max(c.Opacity, HotPanel)), Theme.Orange)
        : Color.FromArgb((int)(255 * c.Opacity), Theme.Black);

    static (Bitmap, Graphics) Canvas(int width, int height, float scale)
    {
        var bitmap = new Bitmap((int)(width * scale), (int)(height * scale), PixelFormat.Format32bppPArgb);
        var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; // ClearType breaks on transparency
        g.ScaleTransform(scale, scale);
        return (bitmap, g);
    }

    static float Ease(float t) => 1 - MathF.Pow(1 - t, 3);

    // The big number: fixed-width digits so it does not jitter, changed digits roll up from below.
    static float DigitWidth(float size) => Advance("0", size) + size * 0.02f;
    static float FpsWidth(string digits, float size) => digits.Length * DigitWidth(size) + Advance(".", size);

    static void Fps(Graphics g, Card c, float size, float x, float top, Color color, Color dot, bool shadow)
    {
        var digits = c.Fps?.ToString("0") ?? "--";
        var step = DigitWidth(size);
        var cap = Ink(size).Height;
        var state = g.Save();
        g.SetClip(new RectangleF(x - 2, top - 4, digits.Length * step + 4, cap + 7), CombineMode.Intersect);
        for (var i = 0; i < digits.Length; i++)
        {
            var changed = c.Previous.Length != digits.Length || c.Previous[i] != digits[i];
            var drop = changed ? (1 - Ease(c.Roll)) * (cap + 8) : 0;
            var digit = digits[i].ToString();
            Number(g, digit, size, color, x + i * step + (step - Advance(digit, size)) / 2, top + drop, shadow);
        }
        g.Restore(state);
        Number(g, ".", size, dot, x + digits.Length * step, top, shadow);
    }

    // Anton leaves a lot of space above its capitals, so text is placed by the ink of a digit.
    static RectangleF Ink(float size)
    {
        using var path = new GraphicsPath();
        path.AddString("0", Theme.Display, 0, size, PointF.Empty, StringFormat.GenericTypographic);
        return path.GetBounds();
    }

    static float Advance(string text, float size)
    {
        using var font = new Font(Theme.Display, size, GraphicsUnit.Pixel);
        using var format = new StringFormat(StringFormat.GenericTypographic);
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces;
        return Measure.MeasureString(text, font, PointF.Empty, format).Width;
    }

    /// <summary>Display text with its capitals starting at <paramref name="top"/>. Returns where it ends.</summary>
    static float Number(Graphics g, string text, float size, Color color, float x, float top, bool shadow = false)
    {
        var y = top - Ink(size).Top;
        if (shadow) Glyphs(Color.FromArgb(180, 0, 0, 0), 1);
        Glyphs(color, 0);
        return x + Advance(text, size);

        void Glyphs(Color fill, float offset)
        {
            using var path = new GraphicsPath();
            path.AddString(text, Theme.Display, 0, size, new PointF(x, y + offset), StringFormat.GenericTypographic);
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
        }
    }

    static Font MonoFont() => new(Theme.Mono, 10, GraphicsUnit.Pixel);

    static float SmallWidth(string text)
    {
        using var font = MonoFont();
        return Measure.MeasureString(text, font, PointF.Empty, StringFormat.GenericTypographic).Width;
    }

    static void Small(Graphics g, string text, float x, float y, Color color, bool shadow = false)
    {
        using var font = MonoFont();
        if (shadow)
        {
            using var dark = new SolidBrush(Color.FromArgb(180, 0, 0, 0));
            g.DrawString(text, font, dark, x, y + 1, StringFormat.GenericTypographic);
        }
        using var brush = new SolidBrush(color);
        g.DrawString(text, font, brush, x, y, StringFormat.GenericTypographic);
    }

    static void SmallRight(Graphics g, string text, float right, float y, Color color, bool shadow = false) =>
        Small(g, text, right - SmallWidth(text), y, color, shadow);

    static void Wrapped(Graphics g, string text, RectangleF area, Color color)
    {
        using var font = MonoFont();
        using var brush = new SolidBrush(color);
        using var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(text, font, brush, area, format);
    }

    static void Fill(Graphics g, Color color, RectangleF area)
    {
        using var brush = new SolidBrush(color);
        g.FillRectangle(brush, area);
    }

    static string Part(float? v, string format, string unit) => v is float f ? f.ToString(format) + unit : "";
    static string Join(params string[] parts) => string.Join(" / ", parts.Where(p => p != ""));

    /// <summary>Temperature, or load when the temperature sensor is not available.</summary>
    static string Reading(float? temp, float? load) =>
        temp != null ? Part(temp, "0", "°") : load != null ? Part(load, "0", "%") : "--";

    /// <summary>Draws every layout with made-up numbers; pass a path to look at them.</summary>
    public static void SelfTest(string? previewPath)
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception("self-test failed: " + what); }

        var card = new Card(144, 98, 6.9f, null, new HardwareReading(24, 58, 81, 73, 234, 9.2f, 16, 25.4f, 64),
            0.24f, 0.81f, 0.58f, 0.40f, true, true, true, true, false);
        var low = card with { Fps = 27, Low1 = 14, Low = true, Hw = card.Hw with { CpuTemp = 91, GpuTemp = 86 } };
        var broken = card with { Fps = null, Error = "run as admin" };

        // Per layout: normal, low, broken. Then move mode and the two animations halfway.
        var cards = new List<Bitmap>();
        foreach (var layout in Enum.GetValues<OverlayLayout>())
            foreach (var state in new[] { card, low, broken })
                cards.Add(Draw(state with { Layout = layout }, 2));
        cards.Add(Draw(card with { Moving = true }, 2));
        cards.Add(Draw(low with { Wipe = 0.3f }, 2));
        cards.Add(Draw(card with { Previous = "139", Roll = 0.4f }, 2));

        // Only the panel is see-through; the text on it stays solid.
        Check(Math.Abs(cards[0].GetPixel(4, 4).A - 255 * 0.65f) < 3, "panel opacity");
        Check(cards[1].GetPixel(4, 4).A >= 255 * HotPanel - 3, "warning stays visible");
        Check(cards[3].Height < cards[0].Height / 3, "strip is compact");
        Check(cards[9].Width < cards[6].Width, "FPS only is smallest");
        using (var empty = Draw(card with { ShowFps = false, ShowCpu = false, ShowGpu = false, ShowRam = false }, 1))
            Check(empty.Height < 40, "empty card");

        if (previewPath != null) Preview(cards, previewPath);
        foreach (var b in cards) b.Dispose();
    }

    static void Preview(List<Bitmap> cards, string path)
    {
        const int columns = 3, cellWidth = 700, gap = 20;
        var rows = cards.Chunk(columns).ToList();
        using var sheet = new Bitmap(columns * cellWidth + gap, rows.Sum(r => r.Max(b => b.Height) + gap) + gap);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(120, 150, 170));
        var y = gap;
        foreach (var row in rows)
        {
            for (var i = 0; i < row.Length; i++) g.DrawImage(row[i], gap + i * cellWidth, y, row[i].Width, row[i].Height);
            y += row.Max(b => b.Height) + gap;
        }
        sheet.Save(path, ImageFormat.Png);
    }
}
