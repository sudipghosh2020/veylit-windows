using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace Veylit;

// Port of LiquidLevel / LiquidShape in LivingLight.swift: the charging light
// pools behind the battery HUD. Two liquid layers move out of phase with each
// other, filling from the left to the battery level, with a bright living edge.
public sealed class LiquidLevel : FrameworkElement
{
    readonly Stopwatch clock = Stopwatch.StartNew();
    bool active, hooked, gentle, animating;
    double level, target, shown, phase, animFrom, animTo, animStart, animSeconds;
    bool springEase;

    public LiquidLevel()
    {
        IsHitTestVisible = false;
        Visibility = Visibility.Collapsed;
    }

    public void Show(double value, bool quiet = false)
    {
        value = Math.Clamp(value, 0, 1);
        gentle = quiet;
        if (!active)
        {
            active = true;
            level = target = value;
            shown = 0;
            phase = clock.Elapsed.TotalSeconds % 100;
            Visibility = Visibility.Visible;
            StartAnimation(0, value, quiet);
            Hook();
            return;
        }
        if (Math.Abs(target - value) < 0.0001) return;
        target = value;
        StartAnimation(shown, value, quiet);
        Hook();
    }

    // Deterministic frame for snapshots.
    internal void ShowStill(double value, double atPhase = 2.4)
    {
        value = Math.Clamp(value, 0, 1);
        active = true;
        gentle = true;
        animating = false;
        level = target = shown = value;
        phase = atPhase;
        Visibility = Visibility.Visible;
        Unhook();
        InvalidateVisual();
    }

    public void Hide()
    {
        if (!active && Visibility == Visibility.Collapsed) return;
        active = false;
        animating = false;
        Visibility = Visibility.Collapsed;
        Unhook();
    }

    void StartAnimation(double from, double to, bool quiet)
    {
        if (!SystemParameters.ClientAreaAnimation || Math.Abs(to - from) < 0.0001)
        {
            shown = to;
            animating = false;
            return;
        }
        animFrom = from;
        animTo = to;
        animStart = clock.Elapsed.TotalSeconds;
        springEase = !quiet;
        animSeconds = quiet ? 0.2 : 1.5;
        animating = true;
    }

    void Hook()
    {
        if (hooked) return;
        hooked = true;
        CompositionTarget.Rendering += OnFrame;
        Unloaded += OnUnloaded;
    }

    void Unhook()
    {
        if (!hooked) return;
        hooked = false;
        CompositionTarget.Rendering -= OnFrame;
        Unloaded -= OnUnloaded;
    }

    void OnUnloaded(object sender, RoutedEventArgs e) => Unhook();

    void OnFrame(object? sender, EventArgs e)
    {
        if (!active) return;
        bool changed = false;
        if (animating)
        {
            double t = (clock.Elapsed.TotalSeconds - animStart) / animSeconds;
            if (t >= 1)
            {
                shown = animTo;
                animating = false;
            }
            else if (t > 0)
            {
                shown = animFrom + (animTo - animFrom) * Ease(t);
            }
            changed = true;
        }
        if (!gentle)
        {
            phase = clock.Elapsed.TotalSeconds % 100;
            changed = true;
        }
        if (changed) InvalidateVisual();
    }

    double Ease(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        if (!springEase) return 1 - Math.Pow(1 - t, 3);
        // Matches the island's spring: response 0.7, damping fraction 0.62.
        double phase = 2 * Math.PI * t * .55 / .7;
        const double damping = .62, frequency = .7846;
        return 1 - Math.Exp(-damping * phase) *
            (Math.Cos(frequency * phase) + damping / frequency * Math.Sin(frequency * phase));
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (!active || w < 1 || h < 1) return;
        double l = Math.Clamp(shown, 0, 1);
        bool low = level <= 0.2;
        Color deep = low ? Color.FromRgb(255, 107, 46) : Color.FromRgb(26, 133, 242);
        Color bright = low ? Color.FromRgb(255, 189, 92) : Color.FromRgb(92, 250, 173);

        var back = Shape(w, h, l, phase * 0.8 + 2.4, 1.7, 5, false);
        var backFill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(WithAlpha(deep, 0.10), 0),
                new GradientStop(WithAlpha(bright, 0.22), 1)
            }
        };
        dc.DrawGeometry(backFill, null, back);

        var front = Shape(w, h, l, phase, 1, 0, false);
        double mid = Math.Max(0.01, l * 0.55);
        double tip = Math.Max(mid, Math.Max(0.02, Math.Min(l, 1)));
        var frontFill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(WithAlpha(deep, 0.16), 0),
                new GradientStop(WithAlpha(deep, 0.34), mid),
                new GradientStop(WithAlpha(bright, 0.50), tip)
            }
        };
        dc.DrawGeometry(frontFill, null, front);

        var edge = Shape(w, h, l, phase, 1, 0, true);
        // WPF has no per-stroke blur in DrawingContext, so layer soft strokes for the glow.
        dc.DrawGeometry(null, Pen(bright, 0.20, 5.0), edge);
        dc.DrawGeometry(null, Pen(bright, 0.38, 2.8), edge);
        dc.DrawGeometry(null, Pen(bright, 0.95, 1.2), edge);
    }

    static Color WithAlpha(Color c, double alpha) =>
        Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), c.R, c.G, c.B);

    static Pen Pen(Color c, double alpha, double width)
    {
        var pen = new Pen(new SolidColorBrush(WithAlpha(c, alpha)), width)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round
        };
        pen.Freeze();
        return pen;
    }

    static StreamGeometry Shape(double w, double h, double level, double phase, double swell, double lead, bool edgeOnly)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            if (!edgeOnly) ctx.BeginFigure(new Point(0, 0), true, true);
            for (int i = 0; i <= 12; i++)
            {
                double y = i / 12.0;
                double wave = (Math.Sin(y * 4 + phase * 5) * 1.6 + Math.Sin(y * 7 - phase * 3.4) * 0.8) * swell + lead;
                var point = new Point(Math.Max(0, w * level + wave), h * y);
                if (edgeOnly && i == 0) ctx.BeginFigure(point, false, false);
                else ctx.LineTo(point, true, false);
            }
            if (!edgeOnly) ctx.LineTo(new Point(0, h), true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
