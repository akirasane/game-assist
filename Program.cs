using GameAssist;

if (args.Contains("--selftest"))
{
    FpsMonitor.SelfTest();
    GameDetector.SelfTest();
    Renderer.SelfTest(args.SkipWhile(a => a != "--selftest").ElementAtOrDefault(1)); // optional preview .png
    Console.WriteLine("self-test passed");
    return;
}

using var single = new Mutex(true, "GameAssist.SingleInstance", out var first);
if (!first) return;

ApplicationConfiguration.Initialize();
Application.Run(new Overlay());
