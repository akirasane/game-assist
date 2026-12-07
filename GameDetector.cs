namespace GameAssist;

static class GameDetector
{
    // Apps that draw frames in fullscreen but are not games. The user's own choice overrides this.
    static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "chrome", "msedge", "firefox", "brave", "opera", "vivaldi",
        "vlc", "mpv", "mpc-hc64", "PotPlayerMini64", "POWERPNT", "mstsc",
    };

    /// <param name="fullscreen">Borderless or fullscreen window covering its monitor.</param>
    /// <param name="rendering">The app has been seen drawing frames.</param>
    /// <param name="rule">The user's saved choice for this app, if any.</param>
    public static bool IsGame(string app, bool fullscreen, bool rendering, bool? rule) =>
        rule ?? (fullscreen && rendering && !NotGames.Contains(app));

    public static void SelfTest()
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception("self-test failed: " + what); }

        Check(IsGame("eldenring", true, true, null), "fullscreen game");
        Check(!IsGame("notepad", false, true, null), "windowed app");
        Check(!IsGame("setup", true, false, null), "fullscreen but not drawing");
        Check(!IsGame("Chrome", true, true, null), "fullscreen browser");
        Check(IsGame("minecraft", false, false, true), "user marked as game");
        Check(!IsGame("eldenring", true, true, false), "user marked as not a game");
    }
}
