using GameAssist;

if (args.Contains("--selftest"))
{
    FpsMonitor.SelfTest();
    GameDetector.SelfTest();
    Updater.SelfTest();
    Renderer.SelfTest(args.SkipWhile(a => a != "--selftest").ElementAtOrDefault(1)); // optional preview .png
    Console.WriteLine("self-test passed");
    return;
}

using var single = new Mutex(true, "GameAssist.SingleInstance", out var first);
if (!first) return;

Updater.Cleanup();
ApplicationConfiguration.Initialize();
var overlay = new Overlay();
Application.Run(overlay);
if (!overlay.Restart) return;

single.Dispose(); // or the new copy sees us and quits
System.Diagnostics.Process.Start(Path.Combine(AppContext.BaseDirectory, "GameAssist.exe"));
