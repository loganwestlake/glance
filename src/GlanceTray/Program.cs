using System;
using System.Linq;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

namespace Glance.Tray;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Environment.SetEnvironmentVariable("OPENCV_VIDEOIO_MSMF_ENABLE_HW_TRANSFORMS", "0"); // fast camera open
        if (args.Contains("--spoofcheck")) { Environment.SetEnvironmentVariable("OPENCV_VIDEOIO_MSMF_ENABLE_HW_TRANSFORMS", "0"); var a = new Application(); int rc = 0; a.Startup += (_, _) => { rc = SpoofCheck.Run(); a.Shutdown(); }; a.Run(); return rc; }
        int st = Array.IndexOf(args, "--selftest");
        if (st >= 0 && st + 1 < args.Length) return SelfTest.Run(args[st + 1]);

        using var mutex = new Mutex(true, @"Local\GlanceTray", out bool first);
        if (!first) return 0; // already running in the tray

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            MessageBox.Show(e.Exception.Message, "Glance", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };
        try { Startup.EnsureFirstRunDefault(); } catch (Exception) { /* registry may be locked down */ }

        using var tray = new TrayApp(app);
        app.Startup += (_, _) =>
        {
            if (args.Contains("--setup")) tray.OpenSetup(Glance.Core.Appearances.Default);
            // Used by the UI smoke test in CI to open the other windows for screenshots.
            if (args.Contains("--panel")) tray.ShowPanel();
            if (args.Contains("--settings")) tray.OpenSettings();
            if (args.Contains("--password")) PasswordWindow.ShowFor(null, () => { });
        };
        return app.Run();
    }
}

/// <summary>The notification-area icon. Left click toggles the panel; right click shows a small menu.</summary>
sealed class TrayApp : IDisposable
{
    readonly Application _app;
    readonly Forms.NotifyIcon _icon;
    PanelWindow? _panel;
    EnrollWindow? _enroll;
    SettingsWindow? _settings;
    DateTime _panelClosedAt;

    public TrayApp(Application app)
    {
        _app = app;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(Assets.Icon(), Forms.SystemInformation.SmallIconSize),
            Text = "Glance",
            Visible = true,
            ContextMenuStrip = BuildMenu(),
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) TogglePanel();
        };
    }

    Forms.ContextMenuStrip BuildMenu()
    {
        var m = new Forms.ContextMenuStrip();
        m.Items.Add("Open Glance", null, (_, _) => ShowPanel());
        m.Items.Add("Test Glance", null, (_, _) => { ShowPanel(); _panel?.RunTest(); });
        m.Items.Add("Settings…", null, (_, _) => OpenSettings());
        m.Items.Add(new Forms.ToolStripSeparator());
        m.Items.Add("Quit Glance", null, (_, _) => _app.Shutdown());
        return m;
    }

    void TogglePanel()
    {
        if (_panel is { IsVisible: true }) { _panel.Hide(); return; }
        // Clicking the icon while the panel is open first deactivates (hides) it; don't immediately reopen.
        if ((DateTime.Now - _panelClosedAt).TotalMilliseconds < 300) return;
        ShowPanel();
    }

    public void ShowPanel()
    {
        if (_panel is null)
        {
            _panel = new PanelWindow(this);
            _panel.Hidden += () => _panelClosedAt = DateTime.Now;
        }
        _panel.ShowNearTray();
    }

    public void OpenSetup(string appearance)
    {
        _panel?.Hide();
        if (_enroll is { IsLoaded: true }) { _enroll.Activate(); return; }
        _enroll = new EnrollWindow(appearance);
        _enroll.Closed += (_, _) => { _enroll = null; _panel?.Refresh(); };
        _enroll.Show();
        _enroll.Activate();
    }

    public void OpenSettings()
    {
        _panel?.Hide();
        if (_settings is { IsLoaded: true }) { _settings.Activate(); return; }
        _settings = new SettingsWindow(this);
        _settings.Closed += (_, _) => { _settings = null; _panel?.Refresh(); };
        _settings.Show();
        _settings.Activate();
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}

static class Assets
{
    public static System.IO.Stream Icon() =>
        typeof(Assets).Assembly.GetManifestResourceStream("glance.ico") ?? throw new InvalidOperationException("Icon missing.");

    /// <summary>The app icon as a WPF image at the closest size to <paramref name="px"/>.</summary>
    public static System.Windows.Media.ImageSource IconImage(int px)
    {
        var decoder = new System.Windows.Media.Imaging.IconBitmapDecoder(Icon(),
            System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        return decoder.Frames.OrderBy(f => Math.Abs(f.PixelWidth - px)).First();
    }
}
