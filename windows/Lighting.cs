using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Veylit;

/// <summary>How the desktop comes back on wake or unlock.</summary>
public enum WakeStyle { Silk, Ripple, Sunrise }

enum LightReaction { PlugIn, Unplug, Glow, Wake }

sealed class LightFrame
{
    public double T, Plug, PlugA, Tail = 420, Hit, HitA, Unplug, UnplugA, Wake = 1, Style, Halo, Warm;
    public bool WakeOn;
}

/// <summary>The Living light timeline (ported from Veylit's LightScore in LivingLight.swift).</summary>
static class LightScore
{
    public const double Arrival = 0.5;

    public static double Duration(LightReaction r, WakeStyle style = WakeStyle.Silk) => r switch
    {
        LightReaction.PlugIn => 10.0,
        LightReaction.Unplug => 0.9,
        LightReaction.Glow => 0.9,
        _ => style switch { WakeStyle.Silk => 1.25, WakeStyle.Ripple => 1.15, _ => 1.35 }
    };

    static double Ramp(double a, double b, double x)
    {
        double k = Math.Clamp((x - a) / (b - a), 0, 1);
        return k * k * (3 - 2 * k);
    }

    public static LightFrame Apply(LightReaction r, WakeStyle style, bool warm, double t, double railLength)
    {
        var u = new LightFrame { T = t };
        switch (r)
        {
            case LightReaction.PlugIn:
                u.Plug = railLength * Math.Pow(Math.Min(t / Arrival, 1), 1.5);
                u.Tail = 420 - 360 * Ramp(Arrival - 0.05, Arrival + 0.6, t);
                u.PlugA = Ramp(0, 0.06, t) * (1 - Ramp(Arrival + 0.35, Arrival + 1.0, t));
                double k = Math.Clamp((t - Arrival) / 1.4, 0, 1);
                u.Hit = 1 - Math.Pow(1 - k, 2.6);
                u.HitA = t < Arrival ? 0 : Math.Pow(1 - k, 1.6);
                double breathe = 0.72 + 0.28 * Math.Sin((t - Arrival) * Math.PI * 0.85);
                u.Halo = Ramp(Arrival - 0.04, Arrival + 0.12, t) * breathe * (1 - Ramp(8.8, 9.95, t));
                break;
            case LightReaction.Unplug:
                double ku = Math.Min(t / 0.5, 1);
                u.Unplug = railLength * (1 - Math.Pow(ku, 1.7) * 0.99);
                u.Tail = 190;
                u.UnplugA = Ramp(0, 0.04, t) * (1 - Ramp(0.4, 0.6, t));
                u.Warm = 1 - Ramp(0.45, 0.88, t);
                u.Halo = 0.7 * (1 - Ramp(0, 0.28, t));
                break;
            case LightReaction.Glow:
                u.Warm = warm ? 1 : 0;
                u.Halo = Ramp(0, 0.3, t) * (1 - Ramp(0.4, 0.88, t)) * 0.8;
                break;
            case LightReaction.Wake:
                double dur = Duration(r, style);
                u.WakeOn = true;
                u.Style = (int)style;
                double kw = Math.Min(t / (dur - 0.2), 1);
                u.Wake = style switch
                {
                    WakeStyle.Silk => 1 - Math.Pow(1 - kw, 2.3),
                    WakeStyle.Ripple => 0.35 * kw + 0.65 * kw * kw * (3 - 2 * kw),
                    _ => 1 - Math.Pow(1 - Math.Pow(kw, 1.25), 1.9)
                };
                double peak = style == WakeStyle.Ripple ? 0.06 : dur - 0.36;
                u.Halo = Ramp(peak - 0.05, peak + 0.08, t) * (1 - Ramp(peak + 0.08, peak + 0.34, t)) * 0.9;
                break;
        }
        return u;
    }
}

sealed class LightCanvas : FrameworkElement
{
    public Action<DrawingContext, Size>? Render;
    public LightCanvas() { IsHitTestVisible = false; ClipToBounds = true; }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        Render?.Invoke(dc, RenderSize);
    }
    public void Redraw() => InvalidateVisual();
}

/// <summary>A click-through, never-activated window over the primary monitor that draws the light.</summary>
sealed class LightOverlay : Window
{
    public readonly LightCanvas Canvas = new();
    public nint Handle;
    public Rect Monitor;
    public double ScaleX = 1, ScaleY = 1;

    public LightOverlay()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0; Top = 0; Width = 1; Height = 1;
        Content = Canvas;
        SourceInitialized += (_, _) =>
        {
            Handle = new WindowInteropHelper(this).Handle;
            long ex = LightNative.GetWindowLongPtr(Handle, -20).ToInt64();
            // WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED
            ex |= 0x20 | 0x80 | 0x08000000 | 0x80000;
            LightNative.SetWindowLongPtr(Handle, -20, new IntPtr(ex));
        };
    }
}

static class LightNative
{
    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")]
    static extern nint MonitorFromPoint(POINT point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfo(nint monitor, ref MONITORINFO info);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static extern nint GetWindowLongPtr(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    public static Rect PrimaryMonitor()
    {
        nint monitor = MonitorFromPoint(new POINT(), 1 /* MONITOR_DEFAULTTOPRIMARY */);
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (monitor != 0 && GetMonitorInfo(monitor, ref info))
            return new Rect(info.Monitor.Left, info.Monitor.Top,
                info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top);
        return new Rect(0, 0, 1920, 1080);
    }
}

/// <summary>
/// Living light on Windows: the light that runs along the screen edge into the island when a
/// charger goes in, back out when it leaves, breathes around the island for a moment, and clears
/// the dark on wake or unlock (Silk, Ripple or Sunrise).
/// </summary>
sealed class LivingLight
{
    const nint Topmost = -1;
    const uint NoMove = 0x0001, NoSize = 0x0002, NoActivate = 0x0010, ShowWindow = 0x0040;
    static readonly SolidColorBrush CoverBrush = Frozen(Color.FromArgb(250, 3, 4, 8));

    readonly Window owner;
    readonly Func<nint> islandHandle;
    readonly Func<Rect> pillDevice;
    readonly Func<bool> quiet;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    readonly DispatcherTimer failsafe = new() { Interval = TimeSpan.FromSeconds(25) };
    readonly Stopwatch watch = new();
    LightOverlay? overlay;
    LightReaction kind;
    WakeStyle style;
    bool warm, covered, arrived, hasPill;
    double duration, frameTime;
    Action? onArrival;
    int frames;
    LightFrame frame = new();
    Rect pill;
    Size canvasSize = new(1, 1);

    public LivingLight(Window owner, Func<nint> islandHandle, Func<Rect> pillDevice, Func<bool> quiet)
    {
        this.owner = owner;
        this.islandHandle = islandHandle;
        this.pillDevice = pillDevice;
        this.quiet = quiet;
        timer.Tick += (_, _) => Tick();
        failsafe.Tick += (_, _) => { failsafe.Stop(); if (covered) Finish(); };
    }

    public bool Quiet => quiet();
    public bool Active => timer.IsEnabled;
    public bool Covered => covered;

    static SolidColorBrush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public bool PlayPlugIn(Action? arrival = null) => Start(LightReaction.PlugIn, WakeStyle.Silk, false, arrival);
    public bool PlayUnplug(Action? arrival = null) => Start(LightReaction.Unplug, WakeStyle.Silk, false, arrival);
    public bool PlayGlow(bool warmLight) => Start(LightReaction.Glow, WakeStyle.Silk, warmLight, null);
    public bool PlayWake(WakeStyle wakeStyle) => Start(LightReaction.Wake, wakeStyle, false, null);

    /// <summary>Puts the dark veil up while nobody can see the desktop (lock, suspend).</summary>
    public void Cover()
    {
        if (!EnsureOverlay()) return;
        Cancel();
        covered = true;
        overlay!.Canvas.Render = RenderOverlay;
        overlay.Canvas.Redraw();
        BringIslandTop();
        failsafe.Stop();
        failsafe.Start();
    }

    public void Cancel()
    {
        timer.Stop();
        failsafe.Stop();
        watch.Stop();
        covered = false;
        if (onArrival != null)
        {
            var pending = onArrival;
            onArrival = null;
            try { pending(); }
            catch (Exception ex) { Island.LogError(ex); }
        }
    }

    public void Finish()
    {
        Cancel();
        if (overlay != null)
        {
            overlay.Canvas.Render = null;
            if (overlay.IsVisible) overlay.Hide();
        }
    }

    /// <summary>Ends everything and closes the overlay so the app can actually quit.</summary>
    public void Shutdown()
    {
        timer.Stop();
        failsafe.Stop();
        watch.Stop();
        covered = false;
        onArrival = null;
        if (overlay != null)
        {
            overlay.Canvas.Render = null;
            try { if (overlay.IsVisible) overlay.Hide(); overlay.Close(); }
            catch (InvalidOperationException) { }
            overlay = null;
        }
    }

    bool Start(LightReaction reaction, WakeStyle wakeStyle, bool warmLight, Action? arrival)
    {
        if (!EnsureOverlay()) return false;
        Cancel();
        kind = reaction;
        style = wakeStyle;
        warm = warmLight;
        duration = LightScore.Duration(reaction, wakeStyle);
        onArrival = arrival;
        arrived = false;
        covered = false;
        hasPill = false;
        frames = 0;
        overlay!.Canvas.Render = RenderOverlay;
        BringIslandTop();
        watch.Restart();
        Tick();
        timer.Start();
        return true;
    }

    bool EnsureOverlay()
    {
        try
        {
            if (overlay == null)
            {
                overlay = new LightOverlay();
                overlay.Canvas.Render = RenderOverlay;
            }
            var dpi = VisualTreeHelper.GetDpi(owner);
            double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
            double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
            var monitor = LightNative.PrimaryMonitor();
            overlay.Monitor = monitor;
            overlay.ScaleX = sx;
            overlay.ScaleY = sy;
            overlay.Width = Math.Max(1, monitor.Width / sx);
            overlay.Height = Math.Max(1, monitor.Height / sy);
            overlay.Left = monitor.Left / sx;
            overlay.Top = monitor.Top / sy;
            if (!overlay.IsVisible) overlay.Show();
            // Exact physical placement on the primary monitor, topmost but under the island.
            LightNative.SetWindowPos(overlay.Handle, Topmost, (int)monitor.Left, (int)monitor.Top,
                (int)monitor.Width, (int)monitor.Height, NoActivate | ShowWindow);
            overlay.UpdateLayout();
            canvasSize = overlay.Canvas.RenderSize;
            if (canvasSize.Width < 10 || canvasSize.Height < 10) canvasSize = new Size(overlay.Width, overlay.Height);
            BringIslandTop();
            return true;
        }
        catch (Exception ex)
        {
            Island.LogError(ex);
            return false;
        }
    }

    void BringIslandTop()
    {
        nint island = islandHandle();
        if (island != 0) LightNative.SetWindowPos(island, Topmost, 0, 0, 0, 0, NoMove | NoSize | NoActivate);
    }

    void Tick()
    {
        if (covered || overlay == null) { timer.Stop(); return; }
        try
        {
            double t = watch.Elapsed.TotalSeconds;
            frames++;
            if (frames <= 2) BringIslandTop();
            var size = overlay.Canvas.RenderSize;
            if (size.Width > 10 && size.Height > 10) canvasSize = size;
            size = canvasSize;

            var dev = pillDevice();
            Rect target;
            if (dev.IsEmpty || dev.Width < 4 || dev.Height < 4)
            {
                double sc = Math.Min(size.Width / 1536.0, size.Height / 864.0);
                target = new Rect((size.Width - 180 * sc) / 2, 0, 180 * sc, 24 * sc);
            }
            else
            {
                var mon = overlay.Monitor;
                target = new Rect((dev.X - mon.Left) / overlay.ScaleX, (dev.Y - mon.Top) / overlay.ScaleY,
                    dev.Width / overlay.ScaleX, dev.Height / overlay.ScaleY);
            }
            if (!hasPill) { pill = target; hasPill = true; }
            else pill = Lerp(pill, target, 0.2);

            double rail = LightArt.RailLength(size.Width, size.Height, pill, Math.Min(size.Width / 1536.0, size.Height / 864.0), false);
            frame = LightScore.Apply(kind, style, warm, Math.Min(t, duration + 0.05), rail);
            if (kind == LightReaction.Wake && Quiet) frame.Halo = 0;
            frameTime = t;

            if (!arrived && t >= LightScore.Arrival && onArrival != null)
            {
                arrived = true;
                var call = onArrival;
                onArrival = null;
                try { call(); }
                catch (Exception ex) { Island.LogError(ex); }
            }
            overlay.Canvas.Redraw();
            if (t >= duration + 0.08) Finish();
        }
        catch (Exception ex)
        {
            Island.LogError(ex);
            Finish();
        }
    }

    void RenderOverlay(DrawingContext dc, Size size)
    {
        if (covered) { dc.DrawRectangle(CoverBrush, null, new Rect(size)); return; }
        if (kind == LightReaction.Wake) LightArt.DrawWake(dc, size, pill, frame, style);
        else LightArt.DrawPower(dc, size, pill, frame);
    }

    static Rect Lerp(Rect a, Rect b, double k) => new(
        a.X + (b.X - a.X) * k, a.Y + (b.Y - a.Y) * k,
        a.Width + (b.Width - a.Width) * k, a.Height + (b.Height - a.Height) * k);
}
