using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Glance.Tray;

/// <summary>Colors, type and small element factories for the dark, rounded Glance look.</summary>
static class Theme
{
    public static readonly FontFamily Font = new("Segoe UI Variable Display, Segoe UI");
    public static readonly FontFamily TextFont = new("Segoe UI Variable Text, Segoe UI");

    public static readonly Color GreenColor = Color.FromRgb(0x34, 0xC7, 0x59);
    public static readonly Color BlueColor = Color.FromRgb(0x0A, 0x84, 0xFF);

    public static readonly Brush Black = Freeze(new SolidColorBrush(Colors.Black));
    public static readonly Brush Panel = Freeze(new SolidColorBrush(Color.FromArgb(0xF2, 0x1C, 0x1C, 0x1E)));
    public static readonly Brush Group = Freeze(new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2E)));
    public static readonly Brush GroupHover = Freeze(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3C)));
    public static readonly Brush Separator = Freeze(new SolidColorBrush(Color.FromRgb(0x3D, 0x3D, 0x40)));
    public static readonly Brush Text = Freeze(new SolidColorBrush(Colors.White));
    public static readonly Brush Secondary = Freeze(new SolidColorBrush(Color.FromRgb(0x8E, 0x8E, 0x93)));
    public static readonly Brush Tertiary = Freeze(new SolidColorBrush(Color.FromRgb(0x48, 0x48, 0x4A)));
    public static readonly Brush Green = Freeze(new SolidColorBrush(GreenColor));
    public static readonly Brush Blue = Freeze(new SolidColorBrush(BlueColor));
    public static readonly Brush BlueHover = Freeze(new SolidColorBrush(Color.FromRgb(0x40, 0x9C, 0xFF)));
    public static readonly Brush Red = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x45, 0x3A)));

    static Brush Freeze(Brush b) { b.Freeze(); return b; }

    /// <summary>
    /// Makes any element clickable. The button-down is marked handled so it never reaches the window's
    /// drag-to-move handler (DragMove swallows the button-up, which used to stop every click from firing).
    /// The click fires on release only if the pointer is still over the element, like a normal button.
    /// </summary>
    public static void OnClick(UIElement element, Action onClick)
    {
        element.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            if (element.IsEnabled) element.CaptureMouse();
        };
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (!element.IsMouseCaptured) return;
            element.ReleaseMouseCapture();
            e.Handled = true;
            if (element.IsEnabled && element.IsMouseOver) onClick();
        };
    }

    public static TextBlock Label(string text, double size = 15, FontWeight? weight = null, Brush? color = null,
        TextAlignment align = TextAlignment.Left) => new()
    {
        Text = text,
        FontFamily = size >= 20 ? Font : TextFont,
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal,
        Foreground = color ?? Text,
        TextAlignment = align,
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>Rounded "pill" button like the big blue buttons in iOS setup screens.</summary>
    public static Border PillButton(string text, Action onClick, bool primary = true, double width = 280)
    {
        var label = Label(text, 16, FontWeights.SemiBold, primary ? Text : Blue, TextAlignment.Center);
        label.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border
        {
            Width = width,
            Height = 50,
            CornerRadius = new CornerRadius(14),
            Background = primary ? Blue : Brushes.Transparent,
            Child = label,
            Cursor = Cursors.Hand,
            Focusable = true,
        };
        b.MouseEnter += (_, _) => { if (b.IsEnabled) b.Background = primary ? BlueHover : GroupHover; };
        b.MouseLeave += (_, _) => b.Background = primary ? Blue : Brushes.Transparent;
        OnClick(b, onClick);
        b.KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space && b.IsEnabled) onClick(); };
        b.IsEnabledChanged += (_, _) => b.Opacity = b.IsEnabled ? 1 : 0.4;
        return b;
    }

    /// <summary>Plain blue text link.</summary>
    public static TextBlock Link(string text, Action onClick, double size = 15)
    {
        var t = Label(text, size, FontWeights.Normal, Blue, TextAlignment.Center);
        t.Cursor = Cursors.Hand;
        t.MouseEnter += (_, _) => t.Opacity = 0.75;
        t.MouseLeave += (_, _) => t.Opacity = 1;
        OnClick(t, onClick);
        return t;
    }

    /// <summary>The window chrome every Glance window shares: rounded, dark, soft shadow, draggable.</summary>
    public static Border Chrome(Window w, UIElement content, Brush background, double radius = 18)
    {
        w.WindowStyle = WindowStyle.None;
        w.AllowsTransparency = true;
        w.Background = Brushes.Transparent;
        w.ResizeMode = ResizeMode.NoResize;
        w.FontFamily = TextFont;
        var border = new Border
        {
            Margin = new Thickness(16),
            CornerRadius = new CornerRadius(radius),
            Background = background,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(0.5),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black },
            Child = content,
        };
        border.MouseLeftButtonDown += (_, e) =>
        {
            // Clickable elements mark the button-down handled (Theme.OnClick), so this only sees empty areas.
            if (e.ButtonState == MouseButtonState.Pressed && !e.Handled) { try { w.DragMove(); } catch (InvalidOperationException) { } }
        };
        w.Content = border;
        return border;
    }

    /// <summary>Round grey "×" close button for the top-right corner.</summary>
    public static FrameworkElement CloseButton(Action onClick)
    {
        var g = new Grid { Width = 30, Height = 30, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 14, 0) };
        var bg = new Ellipse { Fill = Group };
        g.Children.Add(bg);
        var x = new Path
        {
            Data = Geometry.Parse("M 10,10 L 20,20 M 20,10 L 10,20"),
            Stroke = Secondary,
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        g.Children.Add(x);
        g.MouseEnter += (_, _) => bg.Fill = GroupHover;
        g.MouseLeave += (_, _) => bg.Fill = Group;
        OnClick(g, onClick);
        return g;
    }
}
