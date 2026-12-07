using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GameAssist;

/// <summary>The always-on-top readout, plus its tray menu and hotkeys.</summary>
sealed class Overlay : Form
{
    const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
        WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    const int WM_HOTKEY = 0x312, HotkeyShow = 1, HotkeyMove = 2, HotkeyApp = 3;
    const int GWL_STYLE = -16, WS_CAPTION = 0xC00000;

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Blend { public byte Op, Flags, SourceConstantAlpha, AlphaFormat; }
    [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr screen, IntPtr position, ref Size size,
        IntPtr source, ref Point sourcePosition, int colorKey, ref Blend blend, int flags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);

    readonly Settings _settings = Settings.Load();
    readonly FpsMonitor _fps = new();
    readonly HardwareMonitor _hardware = new();
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };     // new readings
    readonly System.Windows.Forms.Timer _animation = new() { Interval = 33 };  // runs only while something moves
    readonly NotifyIcon _tray = new() { Icon = Theme.AppIcon(SystemInformation.SmallIconSize), Text = "GameAssist", Visible = true };
    readonly HashSet<int> _warned = new();
    readonly HashSet<int> _rendering = new(); // stays set through loading screens that stop drawing
    string _app = "";                         // foreground process name
    bool _inGame;
    FpsReading? _reading;
    // Animated bars, 0..1: CPU, GPU, VRAM, RAM.
    readonly float[] _now = new float[4], _goal = new float[4];
    string _shown = "", _previous = "";       // FPS digits, for the roll
    float _fade, _roll = 1, _wipe = 1;
    bool _low, _sized;
    bool _wanted, _dirty, _moving;
    Point _dragFrom;
    ToolStripMenuItem _showItem = null!, _moveItem = null!, _updateItem = null!;
    readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 6 * 60 * 60 * 1000 };
    Release? _update;

    /// <summary>An update was installed: start the new copy after this one closes.</summary>
    public bool Restart { get; private set; }

    public Overlay()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(_settings.X, _settings.Y);
        _tray.ContextMenuStrip = BuildMenu();
        _tray.DoubleClick += (_, _) => ToggleVisible();
        _timer.Tick += (_, _) => Tick();
        _animation.Tick += (_, _) => Animate();
        _updateTimer.Tick += (_, _) => CheckForUpdate();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_LAYERED | WS_EX_NOACTIVATE;
            if (!_moving) p.ExStyle |= WS_EX_TRANSPARENT; // clicks pass through to the game
            return p;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT
        var ok = RegisterHotKey(Handle, HotkeyShow, 0x4006, (uint)Keys.F10)
               & RegisterHotKey(Handle, HotkeyMove, 0x4006, (uint)Keys.F11)
               & RegisterHotKey(Handle, HotkeyApp, 0x4006, (uint)Keys.F9);
        if (!ok) Notify("A hotkey is already used by another app.");
        else if (_settings.OnlyInGames) Notify("Running. The overlay appears when a game is in front. Ctrl+Shift+F9 adds a windowed game.");
        _fps.Start();
        _hardware.Start();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Tick();
        _timer.Start();
        _updateTimer.Start();
        CheckForUpdate();
    }

    async void CheckForUpdate()
    {
        try
        {
            var found = await Updater.Check();
            if (found == null || found.Version == _update?.Version) return;
            _update = found;
            _updateItem.Text = $"UPDATE TO {found.Version}";
            _updateItem.Visible = true;
            Notify($"Version {found.Version} is out. Install it from the tray menu.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
            or KeyNotFoundException or InvalidOperationException) { } // offline or rate limited: the timer tries again
    }

    async void InstallUpdate()
    {
        _updateItem.Enabled = false;
        try
        {
            await Updater.Install(_update!);
            Restart = true;
            Close();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException
            or UnauthorizedAccessException or InvalidDataException)
        {
            _updateItem.Enabled = true;
            Notify("Update failed: " + e.Message);
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY)
        {
            if (m.WParam == HotkeyShow) ToggleVisible();
            else if (m.WParam == HotkeyMove) ToggleMove();
            else if (m.WParam == HotkeyApp) ToggleApp();
        }
        base.WndProc(ref m);
    }

    void Tick()
    {
        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out var pid);
        var reading = _fps.Read(pid);
        if (reading != null) _rendering.Add(pid);

        _app = ProcessName(pid);
        _inGame = GameDetector.IsGame(_app, IsFullscreen(window), _rendering.Contains(pid),
            _settings.AppRules.TryGetValue(_app, out var rule) ? rule : null);
        // Also show while our own menu is open, while moving, and when capture is broken so the error is seen.
        var show = _settings.Visible && (!_settings.OnlyInGames || _inGame || _moving
            || pid == Environment.ProcessId || _fps.Error != null);
        if (reading is { Exclusive: true } && _settings.Visible && _warned.Add(pid))
            Notify("This game uses exclusive fullscreen, which hides overlays. Switch it to borderless, or drag the overlay to another monitor.");

        _wanted = show;
        _reading = reading;
        var digits = reading == null ? "" : ((float)reading.Fps).ToString("0");
        if (digits != _shown) (_previous, _shown, _roll) = (_shown, digits, 0);
        // Leaving needs a few FPS more than entering, so the card does not flicker between the two.
        var low = reading != null && (reading.Fps < 30 || _low && reading.Fps < 35);
        if (low && !_low) _wipe = 0;
        _low = low;

        var hw = _hardware.Latest;
        _goal[0] = (hw.CpuLoad ?? 0) / 100;
        _goal[1] = (hw.GpuLoad ?? 0) / 100;
        _goal[2] = (hw.VramUsed / hw.VramTotal) ?? 0;
        _goal[3] = (hw.RamUsed / hw.RamTotal) ?? 0;

        _dirty = true;
        if (_wanted && !Visible) Visible = true; // starts fully transparent, then fades in
        if (Visible) _animation.Start();

        // Some games push themselves above topmost windows; take the spot back without stealing focus.
        if (Visible) SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x13); // NOSIZE | NOMOVE | NOACTIVATE
    }

    void Animate()
    {
        var target = _wanted ? 1f : 0f;
        var moved = _fade != target;
        _fade = Math.Clamp(_fade + (_wanted ? 0.18f : -0.18f), 0, 1);

        if (_roll < 1 || _wipe < 1)
        {
            _roll = Math.Min(1, _roll + 0.1f);
            _wipe = Math.Min(1, _wipe + 0.04f);
            moved = true;
        }

        for (var i = 0; i < _now.Length; i++)
        {
            var gap = _goal[i] - _now[i];
            if (gap == 0) continue;
            _now[i] = Math.Abs(gap) < 0.005f ? _goal[i] : _now[i] + gap * 0.25f;
            moved = true;
        }

        if (!_wanted && _fade == 0)
        {
            Visible = false;
            _animation.Stop();
        }
        else if (moved || _dirty) Render();
        else _animation.Stop();
    }

    void Render()
    {
        _dirty = false;
        var hw = _hardware.Latest;
        var card = new Card(
            (float?)_reading?.Fps, (float)(_reading?.Low1 ?? 0), (float)(_reading?.FrameMs ?? 0),
            _fps.Error ?? hw.Error, hw, _now[0], _now[1], _now[2], _now[3],
            _settings.ShowFps, _settings.ShowCpu, _settings.ShowGpu, _settings.ShowRam, _moving,
            _settings.Layout, (float)_settings.Opacity, _low, _previous, _roll, _wipe);
        using var bitmap = Renderer.Draw(card, _settings.FontSize / 11f * DeviceDpi / 96f);
        KeepAnchored(bitmap.Size);
        Present(bitmap, (byte)(255 * _fade));
    }

    /// <summary>When the card changes size, the side nearest the screen edge stays where it is.</summary>
    void KeepAnchored(Size size)
    {
        if (_sized && size != Size)
        {
            var area = Screen.FromHandle(Handle).Bounds;
            Location = new Point(
                Left + Width / 2 > area.Left + area.Width / 2 ? Right - size.Width : Left,
                Top + Height / 2 > area.Top + area.Height / 2 ? Bottom - size.Height : Top);
        }
        Size = size;
        _sized = true;
    }

    /// <summary>Hands Windows a bitmap with per-pixel transparency, which normal painting cannot do.</summary>
    void Present(Bitmap bitmap, byte alpha)
    {
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var handle = bitmap.GetHbitmap(Color.FromArgb(0));
        var previous = SelectObject(memory, handle);
        try
        {
            var size = bitmap.Size;
            var source = Point.Empty;
            var blend = new Blend { SourceConstantAlpha = alpha, AlphaFormat = 1 }; // AC_SRC_ALPHA
            UpdateLayeredWindow(Handle, screen, IntPtr.Zero, ref size, memory, ref source, 0, ref blend, 2); // ULW_ALPHA
        }
        finally
        {
            SelectObject(memory, previous);
            DeleteObject(handle);
            DeleteDC(memory);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e) => _dragFrom = e.Location;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_moving && e.Button == MouseButtons.Left)
            Location = new Point(Left + e.X - _dragFrom.X, Top + e.Y - _dragFrom.Y);
    }

    void Notify(string text) => _tray.ShowBalloonTip(6000, "GameAssist", text, ToolTipIcon.Info);

    void ToggleVisible()
    {
        _settings.Visible = !_settings.Visible;
        _showItem.Checked = _settings.Visible;
        _settings.Save();
        Tick();
    }

    /// <summary>Flips whether the app in front counts as a game, and remembers it.</summary>
    void ToggleApp()
    {
        Tick();
        if (_app == "" || _app == Process.GetCurrentProcess().ProcessName) return;
        var game = !_inGame;
        _settings.AppRules[_app] = game;
        _settings.Save();
        Notify($"Overlay will {(game ? "show" : "stay hidden")} in {_app}.");
        Tick();
    }

    static string ProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return ""; } // already exited
    }

    /// <summary>No title bar and covering its whole monitor: borderless or fullscreen.</summary>
    static bool IsFullscreen(IntPtr window)
    {
        if ((GetWindowLong(window, GWL_STYLE) & WS_CAPTION) == WS_CAPTION || !GetWindowRect(window, out var r))
            return false;
        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).Contains(Screen.FromHandle(window).Bounds);
    }

    void ToggleMove()
    {
        _moving = !_moving;
        if (_moving && !_settings.Visible) ToggleVisible();
        _moveItem.Checked = _moving;
        UpdateStyles();
        Tick();
        if (_moving) return;
        Render(); // save where the real card sits, not the move card
        SavePosition();
    }

    void SavePosition()
    {
        (_settings.X, _settings.Y) = (Left, Top);
        _settings.Save();
    }

    ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();
        _showItem = new ToolStripMenuItem("Show overlay", null, (_, _) => ToggleVisible())
            { Checked = _settings.Visible, ShortcutKeyDisplayString = "Ctrl+Shift+F10" };
        _moveItem = new ToolStripMenuItem("Move overlay", null, (_, _) => ToggleMove())
            { ShortcutKeyDisplayString = "Ctrl+Shift+F11" };
        var onlyGames = new ToolStripMenuItem("Show only in games")
            { Checked = _settings.OnlyInGames, CheckOnClick = true, ShortcutKeyDisplayString = "Ctrl+Shift+F9" };
        onlyGames.CheckedChanged += (_, _) => { _settings.OnlyInGames = onlyGames.Checked; _settings.Save(); Tick(); };
        menu.Items.AddRange([_showItem, onlyGames, _moveItem]);

        menu.Items.Add(Choices("Corner", new[] { "Top left", "Top right", "Bottom left", "Bottom right" }, s => s, s =>
        {
            var area = Screen.FromControl(this).Bounds;
            Location = new Point(
                s.EndsWith("left") ? area.Left + 16 : area.Right - Width - 16,
                s.StartsWith("Top") ? area.Top + 16 : area.Bottom - Height - 16);
            SavePosition();
        }));
        menu.Items.Add(Choices("Layout", Enum.GetValues<OverlayLayout>(),
            s => s == OverlayLayout.FpsOnly ? "FPS only" : s.ToString(), s =>
        {
            _settings.Layout = s;
            _settings.Save();
            Tick();
        }, () => _settings.Layout));
        menu.Items.Add(Choices("Size", new[] { 9, 11, 14, 18 }, s => s * 100 / 11 + "%", s =>
        {
            _settings.FontSize = s;
            _settings.Save();
            Tick();
        }, () => _settings.FontSize));
        menu.Items.Add(Choices("Opacity", new[] { 50, 65, 80, 95 }, s => s + "%", s =>
        {
            _settings.Opacity = s / 100.0;
            _settings.Save();
            Tick();
        }, () => (int)Math.Round(_settings.Opacity * 100)));

        var show = new ToolStripMenuItem("Readouts");
        void Toggle(string name, bool on, Action<bool> set)
        {
            var item = new ToolStripMenuItem(name) { Checked = on, CheckOnClick = true };
            item.CheckedChanged += (_, _) => { set(item.Checked); _settings.Save(); Tick(); };
            show.DropDownItems.Add(item);
        }
        Toggle("FPS", _settings.ShowFps, v => _settings.ShowFps = v);
        Toggle("CPU", _settings.ShowCpu, v => _settings.ShowCpu = v);
        Toggle("GPU", _settings.ShowGpu, v => _settings.ShowGpu = v);
        Toggle("RAM", _settings.ShowRam, v => _settings.ShowRam = v);
        menu.Items.Add(show);

        var autostart = new ToolStripMenuItem("Start with Windows") { Checked = Schtasks("/query", "/tn", "GameAssist") };
        autostart.Click += (_, _) =>
        {
            if (autostart.Checked)
            {
                if (Schtasks("/delete", "/tn", "GameAssist", "/f")) autostart.Checked = false;
                return;
            }
            // An elevated logon task must not point at a folder that normal programs can write to.
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) + "\\";
            if (!Application.ExecutablePath.StartsWith(programFiles, StringComparison.OrdinalIgnoreCase))
                Notify("Run install.ps1 first: autostart is only allowed for the copy in Program Files.");
            // shortcut: schtasks defaults (no start on battery, 3-day limit), switch to a task XML if that bites.
            else if (Schtasks("/create", "/tn", "GameAssist", "/tr", $"\"{Application.ExecutablePath}\"",
                         "/sc", "onlogon", "/rl", "highest", "/f"))
                autostart.Checked = true;
            else Notify("Could not create the startup task.");
        };
        menu.Items.Add(autostart);

        _updateItem = new ToolStripMenuItem("Update", null, (_, _) => InstallUpdate()) { Visible = false };
        menu.Items.Add(_updateItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Close());
        ToolStripManager.Renderer = new MenuTheme(); // submenus follow the global renderer
        MenuTheme.Apply(menu.Items);
        menu.MinimumSize = new Size(LogicalToDeviceUnits(300), 0);
        return menu;
    }

    static ToolStripMenuItem Choices<T>(string title, T[] values, Func<T, string> label, Action<T> pick,
        Func<T>? current = null)
    {
        var parent = new ToolStripMenuItem(title);
        foreach (var v in values) parent.DropDownItems.Add(label(v), null, (_, _) => pick(v));
        if (current != null)
            parent.DropDownOpening += (_, _) =>
            {
                for (var i = 0; i < values.Length; i++)
                    ((ToolStripMenuItem)parent.DropDownItems[i]).Checked = Equals(values[i], current());
            };
        return parent;
    }

    public static bool Schtasks(params string[] args)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
            { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) info.ArgumentList.Add(a);
        using var p = Process.Start(info)!;
        return p.WaitForExit(5000) && p.ExitCode == 0;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Stop();
        _animation.Stop();
        _updateTimer.Stop();
        UnregisterHotKey(Handle, HotkeyShow);
        UnregisterHotKey(Handle, HotkeyMove);
        UnregisterHotKey(Handle, HotkeyApp);
        _tray.Dispose();
        _fps.Dispose();
        _hardware.Dispose();
        base.OnFormClosed(e);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // A saved position can point at a monitor that is no longer there.
        if (!Screen.AllScreens.Any(s => s.Bounds.Contains(Location))) Location = new Point(16, 16);
    }
}
