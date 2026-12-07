using System.Diagnostics;
using System.Globalization;

namespace GameAssist;

record FpsReading(double Fps, double Low1, double FrameMs, bool Exclusive);

/// <summary>Reads PresentMon CSV rows and keeps the last 30 s of frame times per swap chain.</summary>
sealed class FpsMonitor : IDisposable
{
    const string Session = "GameAssist";
    static readonly string ExePath = Path.Combine(AppContext.BaseDirectory, "PresentMon.exe");

    sealed class Chain
    {
        public readonly Queue<double> Times = new();
        public double Sum;
        public long LastSeen;
        public bool Exclusive;
    }

    readonly Dictionary<(int Pid, string SwapChain), Chain> _chains = new();
    int _pidCol = -1, _chainCol, _msCol, _modeCol;
    Process? _process;
    string _lastError = "";

    public string? Error { get; private set; }

    public void Start()
    {
        if (!Environment.IsPrivilegedProcess) { Error = "run as admin"; return; }
        if (!File.Exists(ExePath)) { Error = "PresentMon.exe missing"; return; }

        _process = Launch("--output_stdout", "--no_console_stats", "--stop_existing_session",
            "--no_track_gpu", "--no_track_input", "--exclude", "dwm.exe");
        _process.OutputDataReceived += (_, e) => { if (e.Data != null) ParseLine(e.Data); };
        _process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _lastError = e.Data; };
        _process.EnableRaisingEvents = true;
        _process.Exited += (_, _) => Error = "capture stopped " + _lastError;
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    static Process Launch(params string[] args) => Launch(ExePath, args);

    static Process Launch(string exe, string[] args)
    {
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args.Concat(["--session_name", Session])) info.ArgumentList.Add(a);
        return Process.Start(info)!;
    }

    public void ParseLine(string line)
    {
        var f = line.Split(',');
        if (f[0] == "Application")
        {
            int Col(string name) => Array.FindIndex(f, h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
            _pidCol = Col("ProcessID");
            _chainCol = Col("SwapChainAddress");
            _msCol = Col("MsBetweenPresents");
            _modeCol = Col("PresentMode");
            if (_pidCol < 0 || _chainCol < 0 || _msCol < 0) { Error = "unknown PresentMon output"; _pidCol = -1; }
            return;
        }
        if (_pidCol < 0 || f.Length <= Math.Max(_msCol, Math.Max(_pidCol, _chainCol))) return;
        if (!int.TryParse(f[_pidCol], out var pid)) return;
        if (!double.TryParse(f[_msCol], CultureInfo.InvariantCulture, out var ms) || !(ms > 0 && ms < 10_000)) return;

        lock (_chains)
        {
            var key = (pid, f[_chainCol]);
            if (!_chains.TryGetValue(key, out var c)) _chains[key] = c = new Chain();
            c.Times.Enqueue(ms);
            c.Sum += ms;
            while (c.Sum > 30_000) c.Sum -= c.Times.Dequeue();
            c.LastSeen = Environment.TickCount64;
            c.Exclusive = _modeCol >= 0 && _modeCol < f.Length && f[_modeCol].StartsWith("Hardware: Legacy");
        }
    }

    /// <summary>Stats for the busiest swap chain of a process, or null if it is not rendering.</summary>
    public FpsReading? Read(int pid)
    {
        double[] times;
        bool exclusive;
        lock (_chains)
        {
            var now = Environment.TickCount64;
            foreach (var dead in _chains.Where(p => now - p.Value.LastSeen > 3000).Select(p => p.Key).ToList())
                _chains.Remove(dead);
            var best = _chains.Where(p => p.Key.Pid == pid).Select(p => p.Value).MaxBy(c => c.Times.Count);
            if (best == null) return null;
            times = best.Times.ToArray();
            exclusive = best.Exclusive;
        }

        double sum = 0;
        int n = 0;
        while (n < times.Length && sum < 1000) sum += times[times.Length - ++n];

        Array.Sort(times);
        var worst = times.TakeLast(Math.Max(1, times.Length / 100)).Average();
        return new FpsReading(n * 1000 / sum, 1000 / worst, sum / n, exclusive);
    }

    public void Dispose()
    {
        if (_process == null) return;
        // Killing PresentMon alone would leave its trace session running.
        StopSession(AppContext.BaseDirectory);
        if (!_process.WaitForExit(2000)) _process.Kill();
        _process.Dispose();
        _process = null;
    }

    /// <summary>Ends the trace session, using the PresentMon in <paramref name="folder"/> if there is one.</summary>
    public static void StopSession(string folder)
    {
        var exe = Path.Combine(folder, "PresentMon.exe");
        if (!Environment.IsPrivilegedProcess || !File.Exists(exe)) return;
        using var stop = Launch(exe, ["--terminate_existing_session"]);
        stop.WaitForExit(3000);
    }

    public static void SelfTest()
    {
        static void Check(bool ok, string what) { if (!ok) throw new Exception("self-test failed: " + what); }

        var m = new FpsMonitor();
        m.ParseLine("Application,ProcessID,SwapChainAddress,PresentMode,MsBetweenPresents");
        for (var i = 0; i < 198; i++) m.ParseLine("game.exe,7,0x1,Composed: Flip,10.0");
        for (var i = 0; i < 2; i++) m.ParseLine("game.exe,7,0x1,Composed: Flip,50.0");
        m.ParseLine("game.exe,7,0x2,Composed: Flip,1000");   // quieter swap chain is ignored
        m.ParseLine("game.exe,7,0x1,Composed: Flip,NA");     // junk is skipped

        var r = m.Read(7)!;
        Check(Math.Abs(r.Low1 - 20) < 0.01, "1% low " + r.Low1);
        Check(r.Fps is > 90 and < 100, "fps " + r.Fps);
        Check(!r.Exclusive, "not exclusive");
        Check(m.Read(8) == null, "unknown process");

        m.ParseLine("old.exe,9,0x1,Hardware: Legacy Flip,16.6");
        Check(m.Read(9)!.Exclusive, "exclusive fullscreen");
    }
}
