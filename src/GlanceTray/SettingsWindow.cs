using System;
using System.Windows;
using System.Windows.Controls;
using Glance.Core;

namespace Glance.Tray;

/// <summary>iOS Settings-style grouped list. Every change is saved straight away.</summary>
sealed class SettingsWindow : Window
{
    readonly TrayApp _tray;
    readonly StackPanel _content = new() { Margin = new Thickness(24, 20, 24, 24) };
    readonly TextBlock _error = Theme.Label("", 13, null, Theme.Red, TextAlignment.Center);
    GlanceSettings _s = new();

    public SettingsWindow(TrayApp tray)
    {
        _tray = tray;
        Title = "Glance Settings";
        Width = 500;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var outer = new DockPanel();
        var header = Theme.Label("Glance Settings", 22, FontWeights.SemiBold, null, TextAlignment.Center);
        header.Margin = new Thickness(0, 22, 0, 4);
        DockPanel.SetDock(header, Dock.Top);
        outer.Children.Add(header);
        DockPanel.SetDock(_error, Dock.Bottom);
        _error.Margin = new Thickness(20, 0, 20, 14);
        outer.Children.Add(_error);
        outer.Children.Add(new ScrollViewer { Content = _content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var root = new Grid();
        root.Children.Add(outer);
        root.Children.Add(Theme.CloseButton(Close));
        Theme.Chrome(this, root, Theme.Panel, 18);
        Loaded += async (_, _) =>
        {
            var s = await ControlClient.GetSettingsAsync();
            if (s is null) _error.Text = ControlClient.ErrorText(null);
            _s = s ?? new GlanceSettings();
            Build(s is not null);
        };
    }

    static TextBlock Caption(string text)
    {
        var t = Theme.Label(text.ToUpperInvariant(), 12, null, Theme.Secondary);
        t.Margin = new Thickness(16, 8, 0, 6);
        return t;
    }

    void Build(bool connected)
    {
        _content.Children.Clear();

        _content.Children.Add(Caption("Lock Screen"));
        var lockGroup = new Group();
        lockGroup.AddRow("Unlock with Glance", null, Switch(_s.Enabled, v => _s with { Enabled = v }));
        lockGroup.AddRow("Start Scanning Automatically", null, Switch(_s.AutoAttempt, v => _s with { AutoAttempt = v }));
        lockGroup.AddFooter("When on, Glance starts looking for you as soon as you press a key on the lock screen.");
        _content.Children.Add(lockGroup);

        _content.Children.Add(Caption("Security"));
        var sec = new Group();
        var strict = new Segmented(new[] { "Low", "Standard", "High" }, (int)_s.Strictness) { Width = 230 };
        strict.Changed += i => Save(_s with { Strictness = (Strictness)i });
        sec.AddRow("How strict", null, strict);
        sec.AddRow("Anti-photo check", null, Switch(_s.RequireLiveness, v => _s with { RequireLiveness = v }));
        sec.AddRow("Ask me to turn my head", null, Switch(_s.HeadTurnCheck, v => _s with { HeadTurnCheck = v }));
        sec.AddFooter("Higher strictness is pickier about it being you — if it stops recognizing you, lower it or redo setup. "
            + "The anti-photo check works without you moving. The head-turn check is extra security but asks you to move; "
            + "it's off by default. A webcam can't be as secure as an iPhone or Windows Hello camera.");
        _content.Children.Add(sec);

        _content.Children.Add(Caption("Camera"));
        var cam = new Group();
        var camPick = new Segmented(new[] { "1", "2", "3", "4" }, Math.Clamp(_s.CameraIndex, 0, 3)) { Width = 170 };
        camPick.Changed += i => Save(_s with { CameraIndex = i });
        cam.AddRow("Camera", null, camPick);
        var time = new Segmented(new[] { "3s", "4s", "6s", "8s" }, _s.AttemptTimeoutMs switch { <= 3000 => 0, <= 4000 => 1, <= 6000 => 2, _ => 3 }) { Width = 200 };
        time.Changed += i => Save(_s with { AttemptTimeoutMs = new[] { 3000, 4000, 6000, 8000 }[i] });
        cam.AddRow("Scan Time", null, time);
        cam.AddFooter("Pick another camera if your laptop has more than one (for example, an external webcam).");
        _content.Children.Add(cam);

        _content.Children.Add(Caption("Account"));
        var acct = new Group();
        acct.AddRow("Update Windows Password", () => PasswordWindow.ShowFor(null, () => { }), accent: Theme.Blue);
        acct.AddFooter("Do this after you change your Windows password, or Glance will ask you to use your PIN.");
        _content.Children.Add(acct);

        _content.Children.Add(Caption("General"));
        var gen = new Group();
        var startup = new ToggleSwitch(SafeStartupEnabled());
        startup.Toggled += on =>
        {
            try { Startup.Set(on); }
            catch (Exception) { startup.Set(!on, true); _error.Text = "Couldn't change startup setting."; }
        };
        gen.AddRow("Start Glance with Windows", null, startup);
        gen.AddRow("Redo Face Setup", () => { Close(); _tray.OpenSetup(Appearances.Default); });
        _content.Children.Add(gen);

        if (!connected) foreach (UIElement child in _content.Children) child.IsEnabled = child == gen;
    }

    static bool SafeStartupEnabled()
    {
        try { return Startup.IsEnabled(); } catch (Exception) { return false; }
    }

    ToggleSwitch Switch(bool on, Func<bool, GlanceSettings> apply)
    {
        var t = new ToggleSwitch(on);
        t.Toggled += v => Save(apply(v));
        return t;
    }

    async void Save(GlanceSettings next)
    {
        var previous = _s;
        _s = next;
        var r = await ControlClient.SetSettingsAsync(next);
        if (r is { Ok: true }) { _error.Text = ""; return; }
        _s = previous;
        _error.Text = ControlClient.ErrorText(r);
        Build(true);
    }
}
