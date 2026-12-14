using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Glance.Core;

namespace Glance.Tray;

/// <summary>The frosted panel that pops up above the tray icon.</summary>
sealed class PanelWindow : Window
{
    readonly TrayApp _tray;
    readonly StackPanel _body = new();
    readonly TextBlock _status = Theme.Label("", 13, null, Theme.Secondary);
    readonly TranslateTransform _slide = new();
    StatusInfo? _info;
    bool _testing;

    public event Action? Hidden;

    public PanelWindow(TrayApp tray)
    {
        _tray = tray;
        Title = "Glance";
        Width = 372;
        SizeToContent = SizeToContent.Height;
        ShowInTaskbar = false;
        Topmost = true;

        var root = new StackPanel { Margin = new Thickness(18, 18, 18, 14), RenderTransform = _slide };
        var header = new DockPanel { Margin = new Thickness(2, 0, 0, 16) };
        var icon = new Image { Source = Assets.IconImage(64), Width = 46, Height = 46, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        header.Children.Add(icon);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Theme.Label("Glance", 20, FontWeights.SemiBold));
        titles.Children.Add(_status);
        header.Children.Add(titles);
        root.Children.Add(header);
        root.Children.Add(_body);
        var foot = Theme.Label("Your face data never leaves this PC.", 11.5, null, Theme.Secondary, TextAlignment.Center);
        foot.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(foot);

        Theme.Chrome(this, root, Theme.Panel, 16);
        Deactivated += (_, _) => { if (!_testing) HideAnimated(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) HideAnimated(); };
        Render();
    }

    public void ShowNearTray()
    {
        Refresh();
        var area = SystemParameters.WorkArea;
        Show();
        UpdateLayout();
        Left = area.Right - ActualWidth + 4;
        Top = area.Bottom - ActualHeight + 4;
        Activate();
        Opacity = 0;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        _slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    public new void Hide()
    {
        base.Hide();
        Hidden?.Invoke();
    }

    void HideAnimated()
    {
        if (!IsVisible) return;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(110));
        fade.Completed += (_, _) => { BeginAnimation(OpacityProperty, null); Hide(); };
        BeginAnimation(OpacityProperty, fade);
    }

    public async void Refresh()
    {
        _info = await ControlClient.GetStatusAsync();
        Render();
    }

    void Render()
    {
        _body.Children.Clear();
        if (_info is null)
        {
            _status.Text = "Glance service isn't running";
            _status.Foreground = Theme.Red;
            var g = new Group();
            g.AddRow("Try Again", () => Refresh(), accent: Theme.Blue);
            _body.Children.Add(g);
            return;
        }

        bool enrolled = _info.Appearances.Length > 0;
        bool hasAlt = _info.Appearances.Contains(Appearances.Alternate);
        _status.Foreground = Theme.Secondary;
        _status.Text = !enrolled ? "Not set up"
            : !_info.PasswordSet ? "Needs your Windows password"
            : !_info.Enabled ? "Off"
            : $"On · {_info.Appearances.Length} appearance{(_info.Appearances.Length == 1 ? "" : "s")}";

        var unlock = new Group();
        var toggle = new ToggleSwitch(_info.Enabled) { IsEnabled = enrolled };
        toggle.Toggled += async on =>
        {
            var s = await ControlClient.GetSettingsAsync();
            if (s is null) { toggle.Set(!on, true); return; }
            var r = await ControlClient.SetSettingsAsync(s with { Enabled = on });
            if (r is not { Ok: true }) { toggle.Set(!on, true); _status.Text = ControlClient.ErrorText(r); }
            else Refresh();
        };
        unlock.AddRow("Unlock with Glance", null, trailing: toggle);
        _body.Children.Add(unlock);

        var face = new Group();
        if (!enrolled)
            face.AddRow("Set Up Glance", () => _tray.OpenSetup(Appearances.Default), accent: Theme.Blue);
        else
        {
            if (!_info.PasswordSet)
                face.AddRow("Add Your Windows Password", () => PasswordWindow.ShowFor(this, Refresh), accent: Theme.Blue);
            face.AddRow(hasAlt ? "Redo Alternate Appearance" : "Set Up an Alternate Appearance", () => _tray.OpenSetup(Appearances.Alternate));
            face.AddRow("Test Glance", RunTest, trailing: _testTrailing = new ContentControl());
        }
        _body.Children.Add(face);

        if (SystemChecks.PasswordSignInRestricted())
        {
            var warn = new Group();
            warn.AddRow("Password sign-in is turned off", null, accent: Theme.Red);
            warn.AddFooter("Windows is set to hide password sign-in on this PC. Make sure you know your PIN as a backup "
                + "(Settings → Accounts → Sign-in options).");
            _body.Children.Add(warn);
        }

        var more = new Group();
        more.AddRow("Settings", () => _tray.OpenSettings());
        if (enrolled) more.AddRow("Reset Glance", ConfirmReset, accent: Theme.Red, chevron: false);
        _body.Children.Add(more);
    }

    ContentControl? _testTrailing;

    public async void RunTest()
    {
        if (_testing || _testTrailing is null) return;
        _testing = true;
        var spin = new StackPanel { Orientation = Orientation.Horizontal };
        spin.Children.Add(Theme.Label("Look at your camera", 13, null, Theme.Secondary));
        spin.Children.Add(new Spinner(16) { Margin = new Thickness(8, 0, 0, 0) });
        _testTrailing.Content = spin;
        var r = await ControlClient.TestAsync();
        _testing = false;
        bool ok = r is { Success: true };
        _testTrailing.Content = Theme.Label(r is null ? "Service unavailable" : ok ? "Recognized ✓" : FriendlyText.ForReason(r.Reason),
            13, FontWeights.SemiBold, ok ? Theme.Green : Theme.Red);
        await Task.Delay(4000);
        if (_testTrailing is not null) _testTrailing.Content = null;
    }

    async void ConfirmReset()
    {
        _testing = true; // keep panel open behind the dialog
        var answer = MessageBox.Show(this, "This deletes your face data and stored password from this PC. You can set up Glance again anytime.",
            "Reset Glance?", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        _testing = false;
        if (answer != MessageBoxResult.OK) return;
        var r = await ControlClient.ResetAsync();
        if (r is not { Ok: true }) _status.Text = ControlClient.ErrorText(r);
        Refresh();
    }
}

/// <summary>iOS-style grouped list: rounded card with hairline separators between rows.</summary>
sealed class Group : Border
{
    readonly StackPanel _rows = new();

    public Group()
    {
        CornerRadius = new CornerRadius(12);
        Background = Theme.Group;
        Margin = new Thickness(0, 0, 0, 12);
        ClipToBounds = true;
        Child = _rows;
    }

    public void AddRow(string text, Action? onClick, FrameworkElement? trailing = null, Brush? accent = null, bool chevron = true)
    {
        if (_rows.Children.Count > 0)
            _rows.Children.Add(new Border { Height = 0.5, Background = Theme.Separator, Margin = new Thickness(16, 0, 0, 0) });

        var row = new DockPanel { Background = Brushes.Transparent, MinHeight = 46, LastChildFill = true };
        if (trailing is null && onClick is not null && chevron)
            trailing = Theme.Label("›", 22, null, Theme.Tertiary);
        if (trailing is not null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            trailing.Margin = new Thickness(8, 0, 14, 0);
            DockPanel.SetDock(trailing, Dock.Right);
            row.Children.Add(trailing);
        }
        var label = Theme.Label(text, 15, null, accent ?? Theme.Text);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Margin = new Thickness(16, 0, 0, 0);
        row.Children.Add(label);

        if (onClick is not null)
        {
            row.Cursor = Cursors.Hand;
            row.MouseEnter += (_, _) => row.Background = Theme.GroupHover;
            row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is not ToggleSwitch) onClick(); };
        }
        _rows.Children.Add(row);
    }

    public void AddFooter(string text)
    {
        var t = Theme.Label(text, 12, null, Theme.Secondary);
        t.Margin = new Thickness(16, 6, 16, 10);
        _rows.Children.Add(t);
    }
}
