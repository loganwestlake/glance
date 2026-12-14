using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Glance.Core;

namespace Glance.Tray;

/// <summary>Face setup: intro → scan 1 → "first scan complete" → scan 2 → (password) → checkmark.</summary>
sealed class EnrollWindow : Window
{
    const double RingSize = 320, CameraSize = 252;

    readonly string _appearance;
    readonly Grid _stage = new();
    readonly TextBlock _title = Theme.Label("", 26, FontWeights.SemiBold, null, TextAlignment.Center);
    readonly TextBlock _body = Theme.Label("", 15, null, Theme.Secondary, TextAlignment.Center);
    readonly ContentControl _bottom = new() { HorizontalAlignment = HorizontalAlignment.Center };
    readonly TickRing _ring = new() { Width = RingSize, Height = RingSize };
    readonly Ellipse _camera = new() { Width = CameraSize, Height = CameraSize, Fill = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E)) };
    readonly Grid _scanVisual = new() { Width = RingSize, Height = RingSize };
    WriteableBitmap? _bitmap;
    CameraScanner? _scanner;
    int _pass;

    public EnrollWindow(string appearance)
    {
        _appearance = appearance;
        Title = "Set Up Glance";
        Width = 500;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _scanVisual.Children.Add(_camera);
        _scanVisual.Children.Add(_ring);

        var layout = new Grid { Margin = new Thickness(36, 56, 36, 36) };
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });
        _stage.HorizontalAlignment = HorizontalAlignment.Center;
        _stage.VerticalAlignment = VerticalAlignment.Center;
        layout.Children.Add(_stage);
        var texts = new StackPanel { Margin = new Thickness(0, 20, 0, 0) };
        texts.Children.Add(_title);
        _body.Margin = new Thickness(0, 12, 0, 0);
        texts.Children.Add(_body);
        Grid.SetRow(texts, 1);
        layout.Children.Add(texts);
        _bottom.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRow(_bottom, 2);
        layout.Children.Add(_bottom);

        var root = new Grid();
        root.Children.Add(layout);
        root.Children.Add(Theme.CloseButton(Close));
        Theme.Chrome(this, root, Theme.Black, 22);

        Closed += (_, _) => _scanner?.Dispose();
        ShowIntro();
    }

    // ---------- pages ----------

    void Page(UIElement visual, string title, string body, UIElement? bottom)
    {
        _stage.Children.Clear();
        _stage.Children.Add(visual);
        _title.Text = title;
        _body.Text = body;
        _bottom.Content = bottom;
        foreach (var e in new UIElement[] { _stage, _title, _body })
            e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
    }

    void ShowIntro()
    {
        bool alt = _appearance == Appearances.Alternate;
        Page(new GlanceGlyph { Width = 150, Height = 150 },
            alt ? "Set Up an Alternate Appearance" : "How to Set Up Glance",
            alt
                ? "Glance can also recognize you with a different look, like with glasses or a hat. Position your face in the frame, then move your head in a circle."
                : "First, position your face in the camera frame. Then move your head in a circle to show all the angles of your face.",
            Theme.PillButton("Get Started", StartScanning));
    }

    async void StartScanning()
    {
        var settings = await ControlClient.GetSettingsAsync();
        _scanner = new CameraScanner(Dispatcher, settings?.CameraIndex ?? 0);
        _scanner.Frame += OnFrame;
        _scanner.Failed += ShowCameraError;
        _scanner.Start();
        BeginPass(1);
    }

    void BeginPass(int pass)
    {
        _pass = pass;
        _ring.Reset();
        _camera.Opacity = 1;
        Page(_scanVisual, "", "Position your face within the frame.", null);
        _scanner!.BeginPass();
    }

    void OnFrame(ScanFrame f)
    {
        if (_bitmap is null || _bitmap.PixelWidth != f.Width || _bitmap.PixelHeight != f.Height)
        {
            _bitmap = new WriteableBitmap(f.Width, f.Height, 96, 96, PixelFormats.Bgr24, null);
            _camera.Fill = new ImageBrush(_bitmap) { Stretch = Stretch.UniformToFill };
        }
        _bitmap.WritePixels(new Int32Rect(0, 0, f.Width, f.Height), f.Pixels, f.Stride, 0);

        if (_pass == 0) return; // between passes / done: preview only
        if (f.NewTicks.Count > 0) _ring.Light(f.NewTicks);
        _body.Text = f.Hint switch
        {
            ScanHint.NoFace => "Position your face within the frame.",
            ScanHint.TooFar => "Move a little closer.",
            ScanHint.Calibrating => "Hold still…",
            _ => _pass == 1 ? "Move your head slowly to complete the circle." : "Move your head slowly to complete the circle a second time.",
        };
        if (f.PassComplete) PassDone();
    }

    void PassDone()
    {
        int finished = _pass;
        _pass = 0;
        _ring.LightAll();
        _camera.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, TimeSpan.FromMilliseconds(400)));
        if (finished == 1)
        {
            _title.Text = "First Glance scan complete.";
            _body.Text = "Now move your head slowly to complete the circle a second time.";
            _bottom.Content = Theme.PillButton("Continue", () => BeginPass(2));
        }
        else
        {
            Save();
        }
    }

    async void Save()
    {
        var embeddings = _scanner!.Embeddings.ToArray();
        _scanner.Dispose();
        _scanner = null;
        _title.Text = "Saving…";
        _body.Text = "";
        _bottom.Content = new Spinner(28);

        var r = await ControlClient.SaveTemplatesAsync(new SaveTemplatesBody(_appearance, embeddings.Take(SaveTemplatesBody.MaxEmbeddings).ToArray()));
        if (r is not { Ok: true })
        {
            Page(new GlanceGlyph { Width = 120, Height = 120, Brush = Theme.Red }, "Couldn't Save", ControlClient.ErrorText(r),
                Theme.PillButton("Try Again", ShowIntro));
            return;
        }

        var status = await ControlClient.GetStatusAsync();
        if (status is { PasswordSet: false }) ShowPassword();
        else ShowDone();
    }

    void ShowPassword()
    {
        var view = new PasswordView();
        view.Succeeded += ShowDone;
        Page(view, "Enter Your Windows Password", PasswordView.Explanation, null);
        _bottom.Content = view.ContinueButton;
        view.FocusBox();
    }

    void ShowDone()
    {
        var check = new CheckmarkView(130);
        Page(check, "Glance is now set up.",
            "To unlock, lock your PC (Windows + L), press any key, and look at your camera.",
            Theme.PillButton("Done", Close));
        check.Play();
    }

    void ShowCameraError(string message)
    {
        _scanner?.Dispose();
        _scanner = null;
        _pass = 0;
        Page(new GlanceGlyph { Width = 120, Height = 120, Brush = Theme.Secondary }, "Camera Unavailable", message,
            Theme.PillButton("Try Again", StartScanning));
    }
}

/// <summary>Asks once for the Windows password behind the user's PIN; the service checks it before storing.</summary>
sealed class PasswordView : StackPanel
{
    public const string Explanation =
        "Glance needs your Windows password to unlock your PC. It's stored encrypted and only used on this PC.";
    const string WrongText =
        "That password didn't work. If you only use a PIN, reset your password in Settings → Accounts → Sign-in options → Password.";

    readonly PasswordBox _box = new()
    {
        Background = Brushes.Transparent,
        Foreground = Theme.Text,
        CaretBrush = Theme.Text,
        BorderThickness = new Thickness(0),
        FontSize = 16,
        Padding = new Thickness(14, 12, 14, 12),
        VerticalContentAlignment = VerticalAlignment.Center,
    };
    readonly TextBlock _error = Theme.Label("", 13, null, Theme.Red, TextAlignment.Center);
    readonly TextBlock _who = Theme.Label("", 13, null, Theme.Secondary, TextAlignment.Center);

    public Border ContinueButton { get; }
    public event Action? Succeeded;

    public PasswordView()
    {
        Width = 340;
        _who.Text = $"Account: {Environment.UserName}";
        _who.Margin = new Thickness(0, 0, 0, 10);
        Children.Add(_who);
        var field = new Border { CornerRadius = new CornerRadius(12), Background = Theme.Group, Child = _box };
        Children.Add(field);
        _error.Margin = new Thickness(0, 10, 0, 0);
        Children.Add(_error);
        ContinueButton = Theme.PillButton("Continue", Submit);
        _box.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Submit(); };
    }

    public void FocusBox() => Dispatcher.BeginInvoke(() => _box.Focus());

    async void Submit()
    {
        if (_box.Password.Length == 0) { _error.Text = "Enter your password."; return; }
        ContinueButton.IsEnabled = false;
        _error.Text = "";
        var r = await ControlClient.SetPasswordAsync(_box.Password);
        ContinueButton.IsEnabled = true;
        if (r is { Ok: true }) { _box.Clear(); Succeeded?.Invoke(); return; }
        _error.Text = r is { Error: AuthReasons.PasswordWrong } ? WrongText : ControlClient.ErrorText(r);
        _box.SelectAll();
        _box.Focus();
    }
}

/// <summary>Small window for adding/updating the password outside of setup.</summary>
sealed class PasswordWindow : Window
{
    PasswordWindow(Action onDone)
    {
        Title = "Glance Password";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        var view = new PasswordView();
        view.Succeeded += () => { onDone(); Close(); };
        var stack = new StackPanel { Margin = new Thickness(32, 40, 32, 28) };
        stack.Children.Add(Theme.Label("Windows Password", 22, FontWeights.SemiBold, null, TextAlignment.Center));
        var expl = Theme.Label(PasswordView.Explanation, 14, null, Theme.Secondary, TextAlignment.Center);
        expl.Margin = new Thickness(0, 10, 0, 20);
        stack.Children.Add(expl);
        stack.Children.Add(view);
        view.ContinueButton.Margin = new Thickness(0, 20, 0, 0);
        stack.Children.Add(view.ContinueButton);
        var root = new Grid();
        root.Children.Add(stack);
        root.Children.Add(Theme.CloseButton(Close));
        Theme.Chrome(this, root, Theme.Panel, 18);
        Loaded += (_, _) => view.FocusBox();
    }

    public static void ShowFor(Window? owner, Action onDone)
    {
        owner?.Hide();
        var w = new PasswordWindow(onDone);
        w.Show();
        w.Activate();
    }
}
