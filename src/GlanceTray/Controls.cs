using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Glance.Tray;

/// <summary>Glance's own glyph: a ring of dots around a simple smiling face (matches the app icon).</summary>
sealed class GlanceGlyph : FrameworkElement
{
    public Brush Brush { get; set; } = Theme.Text;
    public int Dots { get; set; } = 16;

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size * 0.45;
        for (int i = 0; i < Dots; i++)
        {
            double a = i * 2 * Math.PI / Dots;
            dc.DrawEllipse(Brush, null, new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), r * 0.085, r * 0.085);
        }
        dc.DrawEllipse(Brush, null, new Point(c.X - 0.3 * r, c.Y - 0.18 * r), r * 0.095, r * 0.095);
        dc.DrawEllipse(Brush, null, new Point(c.X + 0.3 * r, c.Y - 0.18 * r), r * 0.095, r * 0.095);
        var smile = new PathGeometry(new[]
        {
            new PathFigure(new Point(c.X - 0.33 * r, c.Y + 0.18 * r), new PathSegment[]
            {
                new ArcSegment(new Point(c.X + 0.33 * r, c.Y + 0.18 * r), new Size(0.38 * r, 0.33 * r), 0, false, SweepDirection.Counterclockwise, true),
            }, false),
        });
        dc.DrawGeometry(null, new Pen(Brush, r * 0.11) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, smile);
    }
}

/// <summary>
/// The setup ring: 60 thin radial ticks around the camera circle. Lit ticks grow longer and turn green
/// with a short eased animation, the way the iPhone setup ring fills in.
/// </summary>
sealed class TickRing : FrameworkElement
{
    public const int Count = 60;
    readonly double[] _progress = new double[Count]; // 0 = grey/short, 1 = green/long
    readonly bool[] _target = new bool[Count];
    TimeSpan _last;
    bool _animating;

    /// <summary>Radius of the inside edge of the ticks, as a fraction of half the element size.</summary>
    public double InnerFraction { get; set; } = 0.86;

    public void Light(IEnumerable<int> ticks)
    {
        foreach (var t in ticks) if (t >= 0 && t < Count) _target[t] = true;
        StartAnimating();
    }

    public void LightAll()
    {
        Array.Fill(_target, true);
        StartAnimating();
    }

    public void Reset()
    {
        Array.Clear(_target);
        Array.Clear(_progress);
        InvalidateVisual();
    }

    void StartAnimating()
    {
        if (_animating) return;
        _animating = true;
        _last = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    void OnFrame(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        double dt = _last == TimeSpan.Zero ? 1 / 60.0 : Math.Min((now - _last).TotalSeconds, 0.1);
        _last = now;
        bool moving = false;
        for (int i = 0; i < Count; i++)
        {
            double goal = _target[i] ? 1 : 0;
            if (Math.Abs(_progress[i] - goal) < 0.001) { _progress[i] = goal; continue; }
            _progress[i] += (goal - _progress[i]) * Math.Min(1, dt * 9); // ~0.25 s ease-out
            moving = true;
        }
        InvalidateVisual();
        if (!moving)
        {
            CompositionTarget.Rendering -= OnFrame;
            _animating = false;
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double half = Math.Min(ActualWidth, ActualHeight) / 2;
        if (half <= 0) return;
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double inner = half * InnerFraction;
        double shortLen = half * 0.055, longLen = half * 0.12;
        var grey = Color.FromRgb(0x5A, 0x5A, 0x5E);
        for (int i = 0; i < Count; i++)
        {
            double p = _progress[i];
            double a = i * 2 * Math.PI / Count;
            double len = shortLen + (longLen - shortLen) * p;
            var col = Lerp(grey, Theme.GreenColor, p);
            var pen = new Pen(new SolidColorBrush(col), half * 0.022) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            double s = Math.Sin(a), co = Math.Cos(a);
            dc.DrawLine(pen, new Point(c.X + inner * s, c.Y - inner * co), new Point(c.X + (inner + len) * s, c.Y - (inner + len) * co));
        }
    }

    static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}

/// <summary>Green circle that draws itself, then a checkmark stroke.</summary>
sealed class CheckmarkView : Grid
{
    readonly Ellipse _circle;
    readonly Path _check;

    public CheckmarkView(double size = 120)
    {
        Width = Height = size;
        double stroke = size * 0.055;
        _circle = new Ellipse { Stroke = Theme.Green, StrokeThickness = stroke, StrokeDashCap = PenLineCap.Round };
        _check = new Path
        {
            Data = Geometry.Parse($"M {size * 0.29},{size * 0.52} L {size * 0.44},{size * 0.67} L {size * 0.72},{size * 0.36}"),
            Stroke = Theme.Green,
            StrokeThickness = stroke,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        Children.Add(_circle);
        Children.Add(_check);
        Reset();
    }

    public void Reset()
    {
        // Dash lengths are in units of stroke thickness.
        double circ = Math.PI * (Width - _circle.StrokeThickness) / _circle.StrokeThickness;
        _circle.StrokeDashArray = new DoubleCollection { circ, circ };
        _circle.StrokeDashOffset = circ;
        double checkLen = Width * 0.6 / _check.StrokeThickness;
        _check.StrokeDashArray = new DoubleCollection { checkLen, checkLen };
        _check.StrokeDashOffset = checkLen;
    }

    public void Play()
    {
        Reset();
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        _circle.BeginAnimation(Shape.StrokeDashOffsetProperty,
            new DoubleAnimation(_circle.StrokeDashOffset, 0, TimeSpan.FromMilliseconds(550)) { EasingFunction = ease });
        _check.BeginAnimation(Shape.StrokeDashOffsetProperty,
            new DoubleAnimation(_check.StrokeDashOffset, 0, TimeSpan.FromMilliseconds(350)) { BeginTime = TimeSpan.FromMilliseconds(450), EasingFunction = ease });
    }
}

/// <summary>iOS-style switch: green track when on, white knob that slides.</summary>
sealed class ToggleSwitch : Border
{
    readonly Ellipse _knob;
    readonly TranslateTransform _move = new();
    bool _on;

    public event Action<bool>? Toggled;

    public ToggleSwitch(bool on)
    {
        Width = 51;
        Height = 31;
        CornerRadius = new CornerRadius(15.5);
        Cursor = Cursors.Hand;
        _knob = new Ellipse
        {
            Width = 27,
            Height = 27,
            Fill = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(2),
            RenderTransform = _move,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.3 },
        };
        Child = _knob;
        Set(on, animate: false);
        MouseLeftButtonUp += (_, _) => { if (IsEnabled) { Set(!_on, true); Toggled?.Invoke(_on); } };
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.4;
    }

    public bool IsOn => _on;

    public void Set(bool on, bool animate)
    {
        _on = on;
        Background = on ? Theme.Green : Theme.Tertiary;
        double x = on ? 20 : 0;
        if (animate)
            _move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase() });
        else
        {
            _move.BeginAnimation(TranslateTransform.XProperty, null);
            _move.X = x;
        }
    }
}

/// <summary>Segmented control (e.g. Low | Standard | High).</summary>
sealed class Segmented : Border
{
    readonly List<Border> _items = new();
    public int Selected { get; private set; }
    public event Action<int>? Changed;

    public Segmented(string[] labels, int selected)
    {
        CornerRadius = new CornerRadius(9);
        Background = Theme.Tertiary;
        Padding = new Thickness(2);
        var grid = new UniformGrid1(labels.Length);
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var item = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 5, 10, 5),
                Cursor = Cursors.Hand,
                Child = Theme.Label(labels[i], 13, FontWeights.SemiBold, null, TextAlignment.Center),
            };
            item.MouseLeftButtonUp += (_, _) => { Select(idx); Changed?.Invoke(idx); };
            _items.Add(item);
            grid.Add(item);
        }
        Child = grid;
        Select(selected);
    }

    void Select(int i)
    {
        Selected = i;
        for (int k = 0; k < _items.Count; k++)
            _items[k].Background = k == i ? new SolidColorBrush(Color.FromRgb(0x63, 0x63, 0x66)) : Brushes.Transparent;
    }

    sealed class UniformGrid1 : Grid
    {
        public UniformGrid1(int n) { for (int i = 0; i < n; i++) ColumnDefinitions.Add(new ColumnDefinition()); }
        public void Add(UIElement e) { SetColumn(e, Children.Count); Children.Add(e); }
    }
}

/// <summary>A small spinning arc used while waiting.</summary>
sealed class Spinner : Grid
{
    public Spinner(double size = 22)
    {
        Width = Height = size;
        double r = size / 2 - 2;
        var arc = new Path
        {
            Data = new PathGeometry(new[]
            {
                new PathFigure(new Point(size / 2, 2), new PathSegment[]
                {
                    new ArcSegment(new Point(size / 2 + r, size / 2), new Size(r, r), 0, false, SweepDirection.Clockwise, true),
                }, false),
            }),
            Stroke = Theme.Secondary,
            StrokeThickness = 2.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        Children.Add(arc);
        var rot = new RotateTransform(0, size / 2, size / 2);
        RenderTransform = rot;
        rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
    }
}
