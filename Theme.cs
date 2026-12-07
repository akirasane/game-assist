using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace GameAssist;

/// <summary>Colors and fonts of the kinetic typography look, shared by the card and the tray menu.</summary>
static class Theme
{
    public static readonly Color Black = Color.FromArgb(11, 11, 11);
    public static readonly Color Paper = Color.FromArgb(237, 233, 225);
    public static readonly Color Label = Color.FromArgb(214, 209, 199);
    public static readonly Color Muted = Color.FromArgb(143, 138, 128);
    public static readonly Color Line = Color.FromArgb(42, 42, 42);
    public static readonly Color Orange = Color.FromArgb(255, 91, 31);

    public static readonly FontFamily Display = Load("Anton-Regular.ttf");
    public static readonly FontFamily Mono = Load("JetBrainsMono-Medium.ttf");

    /// <summary>The logo, at the size closest to <paramref name="size"/>.</summary>
    public static Icon AppIcon(Size size)
    {
        using var stream = typeof(Theme).Assembly.GetManifestResourceStream("icon.ico")!;
        return new Icon(stream, size);
    }

    [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr font, int length, IntPtr reserved, out int count);

    static FontFamily Load(string file)
    {
        using var stream = typeof(Theme).Assembly.GetManifestResourceStream(file)!;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);

        // Never freed: both GDI+ and GDI keep reading the memory while the app runs.
        var memory = Marshal.AllocCoTaskMem(bytes.Length);
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        AddFontMemResourceEx(memory, bytes.Length, IntPtr.Zero, out _); // menus measure text with GDI
        var fonts = new PrivateFontCollection();
        fonts.AddMemoryFont(memory, bytes.Length);
        return fonts.Families[0];
    }
}

/// <summary>Black tray menu with condensed capitals and an orange hover.</summary>
sealed class MenuTheme : ToolStripRenderer
{
    static readonly Font Item = new(Theme.Display, 11.5f);
    static readonly Font Keys = new(Theme.Mono, 7.5f);

    public static void Apply(ToolStripItemCollection items)
    {
        foreach (var item in items.OfType<ToolStripMenuItem>())
        {
            item.Font = Item;
            item.Text = item.Text!.ToUpperInvariant();
            item.Padding = new Padding(0, 4, 0, 4);
            Apply(item.DropDownItems);
        }
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Theme.Black);

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(Theme.Orange);
        e.Graphics.FillRectangle(brush, 0, 0, e.ToolStrip.Width, 3);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        using var brush = new SolidBrush(e.Item.Selected ? Theme.Orange : Theme.Black);
        e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var shortcut = e.Text != e.Item.Text;
        var color = e.Item.Selected ? Theme.Black : shortcut ? Theme.Muted : Theme.Paper;
        var area = e.TextRectangle;
        if (shortcut) area = Rectangle.FromLTRB(0, area.Top, e.Item.Width - area.Height, area.Bottom);
        e.Graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var brush = new SolidBrush(color);
        using var format = new StringFormat
        {
            Alignment = shortcut ? StringAlignment.Far : StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
        };
        e.Graphics.DrawString(e.Text, shortcut ? Keys : Item, brush, area, format);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var side = e.ImageRectangle.Height / 2;
        using var brush = new SolidBrush(e.Item.Selected ? Theme.Black : Theme.Orange);
        e.Graphics.FillRectangle(brush, e.ImageRectangle.Left + (e.ImageRectangle.Width - side) / 2,
            e.ImageRectangle.Top + (e.ImageRectangle.Height - side) / 2, side, side);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item!.Selected ? Theme.Black : Theme.Muted;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Theme.Line);
        e.Graphics.DrawLine(pen, 12, e.Item.Height / 2, e.Item.Width - 12, e.Item.Height / 2);
    }
}
