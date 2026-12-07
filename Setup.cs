using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace GameAssist;

/// <summary>Installing and removing. The release's Setup.exe is this app with the zip embedded.</summary>
static class Setup
{
    const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\GameAssist";

    // The only folder ever installed to or deleted.
    public static readonly string Target = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GameAssist");
    static readonly string Shortcut = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "GameAssist.lnk");

    public static bool HasPayload => typeof(Setup).Assembly.GetManifestResourceInfo("payload.zip") != null;
    public static string Version => typeof(Setup).Assembly.GetName().Version!.ToString(3);

    public static void Install()
    {
        using var stream = typeof(Setup).Assembly.GetManifestResourceStream("payload.zip")!;
        var zip = new MemoryStream();
        stream.CopyTo(zip);
        var bytes = zip.ToArray();

        StopApp();
        Updater.Unpack(bytes, Convert.ToHexString(SHA256.HashData(bytes)), Target);
        FpsMonitor.StopSession(Target);

        var exe = Path.Combine(Target, "GameAssist.exe");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        var link = shell.CreateShortcut(Shortcut);
        link.TargetPath = exe;
        link.Save();

        using var key = Registry.LocalMachine.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "GameAssist");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("DisplayIcon", exe);
        key.SetValue("InstallLocation", Target);
        key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
    }

    /// <summary>Everything but the folder, which holds the running exe. Settings in AppData are kept.</summary>
    public static void Uninstall()
    {
        StopApp();
        FpsMonitor.StopSession(Target);
        Overlay.Schtasks("/delete", "/tn", "GameAssist", "/f"); // fails harmlessly if there is no task
        File.Delete(Shortcut);
        Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false);
    }

    public static void DeleteFolderAfterExit()
    {
        var system = Environment.SystemDirectory;
        Process.Start(new ProcessStartInfo(Path.Combine(system, "cmd.exe"),
            $"/c ping -n 4 127.0.0.1 >nul & rd /s /q \"{Target}\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = system });
    }

    /// <summary>Keeps "Installed apps" right after an in-app update.</summary>
    public static void SetVersion(Version version)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(UninstallKey, true);
            key?.SetValue("DisplayVersion", version.ToString());
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException) { }
    }

    static void StopApp()
    {
        foreach (var p in Process.GetProcessesByName("GameAssist"))
            using (p)
                if (p.Id != Environment.ProcessId)
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
    }
}

/// <summary>The installer window: the overlay's black, orange and condensed capitals.</summary>
sealed class SetupForm : Form
{
    enum State { Ready, Busy, Done, Failed }

    const int W = 460, H = 300, Pad = 28;

    readonly bool _remove;
    readonly Button _primary = new(), _close = new();
    readonly System.Windows.Forms.Timer _animation = new() { Interval = 16 };
    State _state;
    string _error = "";
    float _rise, _sweep;

    public SetupForm(bool remove)
    {
        _remove = remove;
        Text = "GameAssist Setup";
        Icon = Theme.AppIcon(SystemInformation.IconSize);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Theme.Black;
        ClientSize = new Size(Px(W), Px(H));

        Style(_primary, Pad, 200, Theme.Orange, Theme.Black);
        Style(_close, Pad + 212, W - 2 * Pad - 212, Theme.Black, Theme.Paper);
        _primary.Click += (_, _) => Primary();
        _close.Click += (_, _) => Close();
        AcceptButton = _primary;
        CancelButton = _close;

        _animation.Tick += (_, _) =>
        {
            _rise = Math.Min(1, _rise + 0.06f);
            _sweep = (_sweep + 0.012f) % 1;
            Invalidate();
            if (_rise == 1 && _state != State.Busy) _animation.Stop();
        };
        Go(State.Ready);
    }

    /// <summary>The uninstall finished: the caller deletes the folder once the window is gone.</summary>
    public bool Removed => _remove && _state == State.Done;

    int Px(int logical) => logical * DeviceDpi / 96;

    void Style(Button b, int x, int width, Color back, Color fore)
    {
        b.SetBounds(Px(x), Px(228), Px(width), Px(44));
        b.FlatStyle = FlatStyle.Flat;
        b.BackColor = back;
        b.ForeColor = fore;
        b.FlatAppearance.BorderColor = back == Theme.Black ? Theme.Muted : back;
        b.Font = new Font(Theme.Display, Px(20), GraphicsUnit.Pixel);
        b.Cursor = Cursors.Hand;
        Controls.Add(b);
    }

    void Go(State state)
    {
        _state = state;
        _rise = 0;
        _primary.Text = state == State.Failed ? "TRY AGAIN" : state == State.Done ? "LAUNCH"
            : _remove ? "UNINSTALL" : "INSTALL";
        _primary.Visible = state != State.Busy && !(state == State.Done && _remove);
        _close.Visible = state != State.Busy;
        _close.Text = state == State.Ready ? "CANCEL" : "CLOSE";
        _animation.Start();
        Invalidate();
    }

    async void Primary()
    {
        try
        {
            if (_state == State.Done)
            {
                Process.Start(Path.Combine(Setup.Target, "GameAssist.exe"));
                Close();
                return;
            }
            Go(State.Busy);
            await Task.Run(_remove ? Setup.Uninstall : Setup.Install);
            Go(State.Done);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException
            or SecurityException or COMException or Win32Exception or InvalidOperationException)
        {
            _error = e.Message;
            Go(State.Failed);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.ScaleTransform(DeviceDpi / 96f, DeviceDpi / 96f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        using var orange = new SolidBrush(Theme.Orange);
        using var paper = new SolidBrush(Theme.Paper);
        using var label = new SolidBrush(Theme.Label);
        using var mono = new Font(Theme.Mono, 11, GraphicsUnit.Pixel);
        using var right = new StringFormat { Alignment = StringAlignment.Far };

        g.FillRectangle(orange, 0, 0, W, 4);
        g.DrawString("GAMEASSIST / SETUP", mono, label, Pad - 2, 24);
        g.DrawString("V" + Setup.Version, mono, label, new RectangleF(0, 24, W - Pad + 2, 20), right);

        var title = _state switch
        {
            State.Busy => _remove ? "REMOVING" : "INSTALLING",
            State.Done => _remove ? "REMOVED" : "READY",
            State.Failed => "FAILED",
            _ => _remove ? "REMOVE" : "INSTALL",
        };
        var clip = g.Save();
        g.SetClip(new RectangleF(0, 48, W, 100));
        using (var path = new GraphicsPath())
        {
            var drop = MathF.Pow(1 - _rise, 3) * 100; // rises into place, like the overlay's digits
            path.AddString(title, Theme.Display, 0, 80, new PointF(Pad, 40 + drop), StringFormat.GenericTypographic);
            g.FillPath(paper, path);
            var end = path.GetBounds().Right;
            using var dot = new GraphicsPath();
            dot.AddString(".", Theme.Display, 0, 80, new PointF(end + 4, 40 + drop), StringFormat.GenericTypographic);
            g.FillPath(orange, dot);
        }
        g.Restore(clip);

        using (var line = new SolidBrush(Theme.Line)) g.FillRectangle(line, Pad, 156, W - 2 * Pad, 3);
        var width = W - 2 * Pad;
        if (_state == State.Busy)
        {
            g.SetClip(new RectangleF(Pad, 156, width, 3));
            g.FillRectangle(orange, Pad - 120 + _sweep * (width + 120), 156, 120, 3);
            g.ResetClip();
        }
        else if (_state == State.Done) g.FillRectangle(orange, Pad, 156, width * _rise, 3);

        var text = _state switch
        {
            State.Failed => _error,
            State.Done => _remove ? "Your settings were kept." : "Find GameAssist in the Start menu.",
            _ => (_remove ? "From " : "To ") + Setup.Target,
        };
        g.DrawString(text, mono, _state == State.Failed ? orange : label, new RectangleF(Pad - 2, 172, width + 4, 48));
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x84 && m.Result == 1) m.Result = 2; // WM_NCHITTEST: drag the window by its background
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_state == State.Busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; // no half installs
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _animation.Dispose();
        base.OnFormClosed(e);
    }

    /// <summary>Draws each state without installing anything; pass a path to look at them.</summary>
    public static void SelfTest(string? previewPath)
    {
        var shots = new List<Bitmap>();
        foreach (var (remove, state) in new[] { (false, State.Ready), (false, State.Busy), (false, State.Done),
                     (false, State.Failed), (true, State.Ready), (true, State.Done) })
        {
            using var form = new SetupForm(remove) { _error = "Access to the path is denied." };
            (form.StartPosition, form.Location, form.ShowInTaskbar) = (FormStartPosition.Manual, new Point(-4000, -4000), false);
            form.Visible = true; // off screen: buttons are only drawn on a shown form
            form.Go(state);
            (form._rise, form._sweep) = (1, 0.5f);
            var shot = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(shot, new Rectangle(Point.Empty, form.Size));
            shots.Add(shot);
        }
        if (shots[0].GetPixel(shots[0].Width / 2, 1).ToArgb() != Theme.Orange.ToArgb())
            throw new Exception("self-test failed: setup window");

        if (previewPath != null)
        {
            using var sheet = new Bitmap(shots[0].Width * 2 + 30, (shots[0].Height + 10) * 3 + 10);
            using var g = Graphics.FromImage(sheet);
            g.Clear(Color.FromArgb(120, 150, 170));
            for (var i = 0; i < shots.Count; i++)
                g.DrawImage(shots[i], 10 + i % 2 * (shots[0].Width + 10), 10 + i / 2 * (shots[0].Height + 10), shots[i].Width, shots[i].Height);
            sheet.Save(Path.ChangeExtension(previewPath, ".setup.png"));
        }
        foreach (var shot in shots) shot.Dispose();
    }
}
