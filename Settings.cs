using System.Text.Json;

namespace GameAssist;

sealed class Settings
{
    public int X { get; set; } = 16;
    public int Y { get; set; } = 16;
    public int FontSize { get; set; } = 11;
    public double Opacity { get; set; } = 0.65;    // of the panel; text stays solid
    public OverlayLayout Layout { get; set; } = OverlayLayout.Full;
    public bool Visible { get; set; } = true;
    public bool ShowFps { get; set; } = true;
    public bool ShowCpu { get; set; } = true;
    public bool ShowGpu { get; set; } = true;
    public bool ShowRam { get; set; } = true;
    public bool OnlyInGames { get; set; } = true;
    /// <summary>Process name to "show the overlay here", set with the hotkey.</summary>
    public Dictionary<string, bool> AppRules { get; set; } = new();

    static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GameAssist", "settings.json");

    public static Settings Load()
    {
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
            s.FontSize = Math.Clamp(s.FontSize, 8, 32);
            s.Opacity = Math.Clamp(s.Opacity, 0.3, 0.95);
            if (!Enum.IsDefined(s.Layout)) s.Layout = OverlayLayout.Full;
            s.AppRules = new(s.AppRules ?? new(), StringComparer.OrdinalIgnoreCase);
            return s;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new Settings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
