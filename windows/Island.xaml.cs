using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Veylit;

public partial class Island : Window
{
    const string InstanceName = @"Local\Veylit.Windows";
    const string WakeName = @"Local\Veylit.Windows.Wake";
    readonly DispatcherTimer hover = new() { Interval = TimeSpan.FromMilliseconds(100) };
    readonly DispatcherTimer leave = new() { Interval = TimeSpan.FromMilliseconds(320) };
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly bool test;
    readonly string folder;
    bool expanded, pinned, privacy, modal, peeking;
    string card = "Player";
    string? notice;
    DateTime noticeUntil, peekUntil, hudUntil;
    int? hudVolume;
    readonly bool firstRun;
    readonly Forms.NotifyIcon tray = new();
    readonly Dictionary<int, Action> shortcuts = new();
    nint handle;
    LivingLight? light;
    bool lowBatteryWarned;
    enum Look { Notch, Glass, Floating }
    record Preferences(Look Style = Look.Notch, bool Hover = true, bool Clock = false,
        bool OverFullscreen = false, bool StartWithWindows = false,
        bool LivingLight = true, bool LightPower = true, bool LightWake = true, bool LightMoments = true,
        string WakeStyleName = "silk", int WakeTurn = 0,
        string PetName = "", bool PetWalks = true, double RestingScale = 1.0, bool CompactIsland = false,
        bool ShowVisualizer = true, bool StillBrowserBars = false, bool HideBrowserPlayback = false);
    Preferences options = new();
    bool LightsOn => options.LivingLight;
    bool QuietForLight => Surface.Visibility != Visibility.Visible || WindowState == WindowState.Minimized;
    bool Floating => options.Style == Look.Floating;
    bool ShowsTrackInIsland => !options.HideBrowserPlayback || !browser;
    PetKind? PetChoice => Enum.TryParse<PetKind>(options.PetName, true, out var kind) ? kind : null;
    double RestingScale => Math.Clamp(options.RestingScale, 0, 1);
    // The resting island narrows with the slider, but never so far that a pet can't turn around.
    double RestingBaseWidth => Math.Max(PetChoice != null ? 96 : 36, 36 + 144 * RestingScale);
    double RestingWing(double natural) => natural == 0 ? 0 : Math.Min(natural, Math.Max(28, natural * RestingScale));
    double BarHeight => Floating ? 18 : 24;
    double PetStrip => PetChoice == PetKind.Bunny ? 27 : 21;
    bool petVisiting, wavesSettled, tabSliding, cardSwiping;
    int hWheelAccum;
    Point cardSwipeStart;
    DateTime hWheelLast = DateTime.MinValue, hWheelCooldown = DateTime.MinValue;
    readonly Random petDice = new();
    readonly DispatcherTimer petTimer = new();
    string SettingsPath => Path.Combine(folder, "settings.json");
    Brush Mint => (Brush)FindResource("Mint");
    static Visibility VisibleIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    [STAThread]
    public static int Main(string[] args)
    {
        bool test = args.Contains("--smoke-test");
        using var instance = new Mutex(true, InstanceName + (test ? ".Test" : ""), out bool first);
        if (!first)
        {
            // A second launch wakes the copy already in the tray instead of doing nothing.
            if (!test)
            {
                Native.AllowSetForegroundWindow(-1);
                WakeRunningInstance(WakeName);
            }
            return 0;
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) => {
            if (e.ExceptionObject is Exception error) LogError(error);
        };
        var app = new Application();
        app.DispatcherUnhandledException += (_, e) => { LogError(e.Exception); e.Handled = true; };
        var island = new Island(test);
        if (!test)
        {
            try
            {
                using var wake = new EventWaitHandle(false, EventResetMode.AutoReset, WakeName);
                RegisteredWaitHandle? waiting = null;
                waiting = ThreadPool.RegisterWaitForSingleObject(wake, (_, _) => {
                    try { island.Dispatcher.InvokeAsync(island.WakeFromSecondInstance); }
                    catch (Exception) { }
                }, null, Timeout.Infinite, false);
                island.Closed += (_, _) => { try { waiting?.Unregister(null); } catch (Exception) { } };
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException)
            {
                LogError(ex);
            }
        }
        return app.Run(island);
    }

    static void WakeRunningInstance(string name)
    {
        // The first copy may still be starting, so retry briefly before giving up.
        for (int attempt = 0; attempt < 25; attempt++)
        {
            try
            {
                using var wake = EventWaitHandle.OpenExisting(name);
                wake.Set();
                // Stay alive briefly so the foreground lock we just released is still active
                // while the running copy brings its window to the front.
                Thread.Sleep(400);
                return;
            }
            catch (WaitHandleCannotBeOpenedException) { Thread.Sleep(100); }
            catch (Exception) { return; }
        }
    }

    internal static void LogError(Exception error)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veylit");
            Directory.CreateDirectory(dir);
            var log = Path.Combine(dir, "error.log");
            var info = new FileInfo(log);
            if (info.Exists && info.Length > 1_000_000) File.WriteAllText(log, "");
            File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {error}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception) { }
    }

    // Called when Veylit is launched while it is already running.
    public void WakeFromSecondInstance()
    {
        if (test || modal) return;
        Expand(DefaultCard(), true);
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        RefreshStatus();
    }

    public Island(bool testing)
    {
        test = testing;
        folder = test ? Path.Combine(Path.GetTempPath(), Path.GetRandomFileName())
                      : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veylit");
        InitializeComponent();
        firstRun = !File.Exists(SettingsPath);
        try
        {
            if (File.Exists(SettingsPath))
                options = System.Text.Json.JsonSerializer.Deserialize<Preferences>(File.ReadAllText(SettingsPath)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        InitPet();
        Center();
        Surface.SizeChanged += (_, _) => Shape();
        foreach (RadioButton tab in Tabs.Children)
            tab.Click += (_, _) => Expand((string)tab.Tag, true);
        Tabs.PreviewMouseLeftButtonDown += (_, _) => { if (!privacy) tabSliding = true; };
        Tabs.PreviewMouseMove += (_, e) => {
            if (!tabSliding || privacy || e.LeftButton != MouseButtonState.Pressed) return;
            if (SlideToTab(e.GetPosition(Tabs), true) && !Tabs.IsMouseCaptured) Tabs.CaptureMouse();
        };
        Tabs.PreviewMouseLeftButtonUp += (_, _) => EndTabSlide();
        Tabs.LostMouseCapture += (_, _) => tabSliding = false;
        Tabs.PreviewMouseWheel += (_, e) => {
            if (privacy || e.Delta == 0) return;
            StepTab(e.Delta > 0 ? -1 : 1);
            e.Handled = true;
        };
        Cards.PreviewMouseLeftButtonDown += (_, e) => {
            if (privacy || IsInteractive(e.OriginalSource as DependencyObject)) return;
            cardSwiping = true;
            cardSwipeStart = e.GetPosition(Cards);
        };
        Cards.PreviewMouseMove += (_, e) => {
            if (!cardSwiping || privacy || e.LeftButton != MouseButtonState.Pressed) return;
            var pos = e.GetPosition(Cards);
            double dx = pos.X - cardSwipeStart.X, dy = pos.Y - cardSwipeStart.Y;
            if (Math.Abs(dx) >= 48 && Math.Abs(dx) > Math.Abs(dy) * 1.5)
            {
                cardSwiping = false;
                StepTab(dx < 0 ? 1 : -1);
                e.Handled = true;
            }
        };
        Cards.PreviewMouseLeftButtonUp += (_, _) => cardSwiping = false;
        Cards.LostMouseCapture += (_, _) => cardSwiping = false;
        hover.Tick += (_, _) => {
            hover.Stop();
            if (Surface.IsMouseOver && !expanded && options.Hover) Expand(DefaultCard(), false);
        };
        leave.Tick += (_, _) => {
            leave.Stop();
            if (!pinned && !Surface.IsMouseOver) Collapse();
        };
        Deactivated += (_, _) => { if (expanded && pinned && !modal) Collapse(); };
        SourceInitialized += (_, _) => {
            handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle).AddHook(Messages);
            Center();
            SetupTray();
        };
        Loaded += (_, _) => {
            if (!test) SyncStartup();
            SetupTools();
            if (!test) SetupMedia();
            if (!test)
            {
                light = new LivingLight(this, () => handle, PillDevice, () => QuietForLight);
                Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerMode;
                Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
            }
            Refresh();
            clock.Tick += (_, _) => {
                try { Refresh(); }
                catch (Exception ex) { LogError(ex); }
            };
            clock.Start();
            if (!test && firstRun)
                tray.ShowBalloonTip(5000, "Veylit is running",
                    "Hover at the top centre or press Ctrl+Alt+Space. Right-click the tray icon to change the style or quit.",
                    Forms.ToolTipIcon.None);
            if (test) Dispatcher.InvokeAsync(RunSmokeTest, DispatcherPriority.ApplicationIdle);
        };
        Closed += (_, _) => {
            if (!test)
            {
                Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerMode;
                Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
                light?.Shutdown();
                light = null;
            }
            foreach (int id in shortcuts.Keys) Native.UnregisterHotKey(handle, id);
            Native.RemoveClipboardFormatListener(handle);
            petTimer.Stop();
            tray.Visible = false;
            tray.Dispose();
            SaveNote();
            StopMedia();
            SetAwake(false);
            StopShare();
        };
    }

    void Center()
    {
        // Position in physical pixels on the primary monitor so the island stays centred
        // at any display scaling and when the primary monitor is not at the desktop origin.
        if (handle != 0 && Native.CenterTop(handle, Width)) return;
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = 0;
    }

    // Same virtual notch dimensions and cubic corner control points as IslandShape in Design.swift.
    void Shape()
    {
        double w = Surface.ActualWidth, h = Surface.ActualHeight;
        if (w < 10 || h < 10) return;
        bool glass = Floating || (options.Style == Look.Glass && (expanded || peeking));
        bool liquid = glass && !SystemParameters.HighContrast;
        Shell.Fill = liquid ? (Brush)FindResource("Glass") : Brushes.Black;
        Shell.Stroke = dragTarget ? Brushes.White : null;
        double radius = expanded ? 32 : peeking ? (Floating ? 26 : 24) : Floating ? 9 : 12;
        if (Floating)
            Shell.Data = new RectangleGeometry(new Rect(0, 0, w, h), radius, radius);
        else
        {
            const double f = 7;
            double r = Math.Min(radius, (h - f) / 1.05);
            double reach = Math.Min(r * 1.18, h - f), c = r * .34;
            Shell.Data = Geometry.Parse(FormattableString.Invariant(
                $"M0,0 Q{f},0 {f},{f} V{h-reach} C{f},{h-c} {f+c},{h} {f+reach},{h} H{w-f-reach} C{w-f-c},{h} {w-f},{h-c} {w-f},{h-reach} V{f} Q{w-f},0 {w},0 Z"));
        }
        Surface.Clip = Shell.Data;
        // The liquid glass catches light along the diagonal and a soft highlight near the top left;
        // its rim is stroked over the sheen so the edge stays crisp.
        Sheen.Visibility = VisibleIf(liquid);
        RimLine.Data = Shell.Data;
        RimLine.Stroke = dragTarget ? Brushes.White : (Brush)FindResource("Rim");
        RimLine.StrokeThickness = expanded || peeking ? 1.3 : 1.1;
        RimLine.Visibility = VisibleIf(liquid || dragTarget);
    }

    // A damped spring sampled by WPF. Retarget from the current animated value on interruption.
    sealed class Spring : IEasingFunction
    {
        public double Response { get; init; }
        public double Damping { get; init; }
        public double Ease(double t)
        {
            double phase = 2 * Math.PI * t * .55 / Response;
            double frequency = Math.Sqrt(1 - Damping * Damping);
            return 1 - Math.Exp(-Damping * phase) *
                (Math.Cos(frequency * phase) + Damping / frequency * Math.Sin(frequency * phase));
        }
    }

    bool testMotion;
    void ResizeIsland(double width, double height)
    {
        double inset = Floating ? (expanded || peeking ? 30 : 3) : 0;
        if (Surface.Margin.Top != inset) Surface.Margin = new Thickness(0, inset, 0, 0);
        var spring = expanded || peeking ? new Spring { Response = .36, Damping = .8 }
                                         : new Spring { Response = .30, Damping = .94 };
        void Resize(DependencyProperty property, double target)
        {
            if ((double)Surface.GetAnimationBaseValue(property) == target) return;
            double from = (double)Surface.GetValue(property);
            Surface.SetValue(property, target);
            Surface.BeginAnimation(property, !testMotion && (test || !SystemParameters.ClientAreaAnimation) ? null :
                new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(550)) {
                    EasingFunction = spring, FillBehavior = FillBehavior.Stop
                });
        }
        Resize(WidthProperty, width + (Floating ? 0 : 14));
        Resize(HeightProperty, height);
    }

    void LayoutCard()
    {
        if (!expanded) return;
        int height = privacy ? 92 : card switch {
            "Player" => hasMedia ? (options.CompactIsland ? 116 : 138) : 72,
            "FocusCard" => running || paused || finished ? 104 : 88,
            "Shelf" => shelf.Count == 0 ? 100 : 128,
            "Today" or "DropCard" => 120,
            "Devices" => 100,
            "Help" => 134,
            _ => 164
        };
        Cards.Height = height;
        Header.Height = new GridLength(Floating ? 44 : 36);
        Expanded.Width = options.CompactIsland ? 432 : 460;
        ResizeIsland(Expanded.Width + 40, Header.Height.Value + 10 + height + 18 + (Status.Visibility == Visibility.Visible ? 22 : 0));
    }

    string DefaultCard() => ringing ? "Today" : hasMedia && playing ? "Player" :
        running || paused || finished ? "FocusCard" : card is "Help" or "Devices" or "Note" ? "Player" : card;

    void Expand(string name, bool pin)
    {
        hover.Stop();
        leave.Stop();
        Surface.Visibility = Visibility.Visible;
        bool changed = !expanded || card != name;
        if (!expanded) SetHoverScale(false);
        if (card != name) notice = null;
        expanded = true;
        peeking = false;
        pinned = pin;
        card = name;
        Compact.Visibility = Peek.Visibility = Visibility.Collapsed;
        ChargeLiquid.Hide();
        CancelPet();
        Expanded.Visibility = Visibility.Visible;
        Tabs.IsEnabled = !privacy;
        foreach (RadioButton tab in Tabs.Children)
            tab.IsChecked = !privacy && (string)tab.Tag == name;
        foreach (FrameworkElement item in Cards.Children)
            item.Visibility = VisibleIf(item.Name == (privacy ? "Private" : name));
        if (changed && !test)
            Cards.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        if (pin && !test) Activate();
        if (pin && !privacy)
        {
            if (name == "Note") Editor.Focus();
            if (name == "Clips") Search.Focus();
        }
        if (name == "Shelf") ShowFiles();
        if (name == "Player" && !test) RefreshMedia();
        ShowPlayer();
        RefreshStatus();
        Shape();
    }

    void Collapse()
    {
        hover.Stop();
        leave.Stop();
        SaveNote();
        expanded = pinned = peeking = false;
        notice = null;
        Expanded.Visibility = Visibility.Collapsed;
        RenderCompact();
        Shape();
    }

    void SetHoverScale(bool over)
    {
        if (test || !SystemParameters.ClientAreaAnimation) return;
        double target = over ? 1.06 : 1;
        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(140)) {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        HoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        HoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    void OnEnter(object sender, MouseEventArgs e)
    {
        leave.Stop();
        if (!expanded && !peeking) SetHoverScale(true);
        if (!test && !expanded && options.Hover)
        {
            hover.Interval = TimeSpan.FromMilliseconds(peeking ? 50 : 100);
            hover.Start();
        }
    }

    void OnLeave(object sender, MouseEventArgs e)
    {
        hover.Stop();
        SetHoverScale(false);
        if (expanded && !pinned) leave.Start();
    }

    void OnPress(object sender, MouseButtonEventArgs e)
    {
        if (!expanded) { Expand(DefaultCard(), true); e.Handled = true; }
        else if (!pinned && !Pin.IsMouseOver) { pinned = true; Activate(); RefreshStatus(); }
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Collapse();
        if (e.Key == Key.Space && expanded && !privacy && card == "Player" && hasMedia &&
            e.OriginalSource is not System.Windows.Controls.Primitives.ButtonBase)
        {
            e.Handled = true;
            Transport(Play, e);
        }
    }

    void OpenCard(object sender, RoutedEventArgs e)
    {
        string name = (string)((Button)sender).Tag;
        Expand(card == name ? DefaultCard() : name, true);
    }

    void EndTabSlide()
    {
        tabSliding = false;
        if (Tabs.IsMouseCaptured) Tabs.ReleaseMouseCapture();
    }

    bool SlideToTab(Point pos, bool pin)
    {
        for (int i = 0; i < Tabs.Children.Count; i++)
        {
            if (Tabs.Children[i] is not RadioButton tab) continue;
            var origin = tab.TranslatePoint(new Point(0, 0), Tabs);
            if (pos.X >= origin.X && pos.X <= origin.X + tab.ActualWidth)
            {
                string tag = (string)tab.Tag;
                if (card != tag)
                {
                    Expand(tag, pin);
                    return true;
                }
                return false;
            }
        }
        return false;
    }

    void StepTab(int delta)
    {
        int current = -1;
        for (int i = 0; i < Tabs.Children.Count; i++)
            if (Tabs.Children[i] is RadioButton tab && (string)tab.Tag == card) { current = i; break; }
        int next = current < 0 ? 0 : Math.Clamp(current + delta, 0, Tabs.Children.Count - 1);
        if (Tabs.Children[next] is RadioButton target && (string)target.Tag != card)
            Expand((string)target.Tag, pinned);
    }

    static bool IsInteractive(DependencyObject? source)
    {
        while (source != null)
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase
                or System.Windows.Controls.Primitives.TextBoxBase
                or System.Windows.Controls.Primitives.RangeBase
                or System.Windows.Controls.Primitives.ScrollBar
                or System.Windows.Controls.ListBoxItem)
                return true;
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    void TogglePin(object sender, RoutedEventArgs e)
    {
        pinned = !pinned;
        if (pinned) Activate();
        RefreshStatus();
    }

    void PrivacyClick(object sender, RoutedEventArgs e) => TogglePrivacy();
    void TogglePrivacy()
    {
        privacy = !privacy;
        notice = null;
        peeking = false;
        hudUntil = DateTime.MinValue;
        if (expanded) Expand(card, true);
        RenderCompact();
    }

    void Notify(string message)
    {
        notice = message;
        noticeUntil = DateTime.UtcNow.AddSeconds(3);
        RefreshStatus();
        RenderCompact();
    }

    void RefreshStatus()
    {
        Pin.Foreground = pinned ? Brushes.White : (Brush)FindResource("Dim");
        Pin.Content = pinned ? "\uE840" : "\uE718";
        Pin.ToolTip = pinned ? "Unpin" : "Keep open";
        Status.Text = privacy ? "" : notice ?? (card == "Note" && noteDirty ? "Saving…" : "");
        Status.Visibility = VisibleIf(Status.Text.Length > 0);
        LayoutCard();
    }

    void PeekTrack()
    {
        if (expanded || privacy || !ShowsTrackInIsland || Surface.IsMouseOver && !test) return;
        peekUntil = DateTime.UtcNow.AddSeconds(3.2);
        peeking = true;
        RenderCompact();
    }

    void ShowHud(int? volume, double seconds = 1.6)
    {
        if (expanded || privacy) return;
        hudVolume = volume;
        hudUntil = DateTime.UtcNow.AddSeconds(seconds);
        RenderCompact();
    }

    // MARK: pet

    void InitPet()
    {
        Pet.SetKind(PetChoice);
        Pet.Away = () => Native.IdleSeconds() > 180;
        Pet.FloorChanged += down => { if (!expanded && !peeking) RenderCompact(); };
        Pet.VisitDone += () => {
            petVisiting = false;
            Pet.Leave();
            if (!expanded) RenderCompact();
            SchedulePetVisit();
        };
        petTimer.Tick += (_, _) => TryPetVisit();
        SchedulePetVisit(true);
    }

    void CancelPet()
    {
        petVisiting = false;
        Pet.Leave();
        Pet.Hide();
    }

    void SchedulePetVisit(bool first = false)
    {
        petTimer.Stop();
        if (test || PetChoice == null || !options.PetWalks || !SystemParameters.ClientAreaAnimation) return;
        petTimer.Interval = TimeSpan.FromSeconds(first ? 20 : 60 + petDice.NextDouble() * 50);
        petTimer.Start();
    }

    // Pets pass through while music, a timer or the shelf has the island.
    void TryPetVisit()
    {
        petTimer.Stop();
        if (PetChoice == null || !options.PetWalks) return;
        bool company = !expanded && !peeking && !privacy && notice == null && !(DateTime.UtcNow < hudUntil) &&
            (running || paused || finished || (hasMedia && playing && ShowsTrackInIsland) || shelf.Count > 0);
        if (petVisiting || !company || (Surface.IsMouseOver && !test) || modal)
        {
            SchedulePetVisit();
            return;
        }
        petVisiting = true;
        RenderCompact();
        SchedulePetVisit();
    }

    void RenderCompact()
    {
        if (expanded) return;
        peeking &= !privacy && hasMedia && ShowsTrackInIsland && DateTime.UtcNow < peekUntil && notice == null;
        Peek.Visibility = VisibleIf(peeking);
        Compact.Visibility = VisibleIf(!peeking);
        if (peeking)
        {
            ChargeLiquid.Hide();
            CancelPet();
            Peek.Width = options.CompactIsland ? 280 : 332;
            ResizeIsland(Peek.Width + 40, Floating ? 60 : 84);
            UpdateWave();
            return;
        }
        int wing = 0;
        bool music = false, timer = false, bar = false, batteryHud = false, idle = false;
        Badge.Text = Summary.Text = Detail.Text = "";
        Detail.Foreground = Brushes.White;
        Summary.FontFamily = FontFamily;
        if (privacy)
        {
            Summary.FontFamily = new FontFamily("Segoe MDL2 Assets");
            Summary.Text = "\uED1A";
        }
        else if (ringing) (Badge.Text, Detail.Text, wing) = ("\uE7EC", "Alarm", 42);
        else if (notice != null) (Summary.Text, wing) = (notice, 60);
        else if (DateTime.UtcNow < hudUntil)
        {
            wing = 60;
            if (hudVolume is int level)
            {
                Badge.Text = level <= 0 ? "\uE74F" : "\uE767";
                HudFill.Width = Math.Clamp(level * .34, 0, 34);
                bar = true;
            }
            else
            {
                (Badge.Text, Detail.Text) = (PowerIcon.Text, battery);
                batteryHud = true;
            }
        }
        else if (running || paused || finished)
        {
            timer = true;
            wing = 58;
            Detail.Text = finished ? "Done" : Countdown.Text;
            Detail.Foreground = paused ? (Brush)FindResource("Dim") : Mint;
        }
        else if (hasMedia && playing && ShowsTrackInIsland)
        {
            music = true;
            wing = 36;
            if (Cover.ImageSource == null) Badge.Text = "\uE8D6";
        }
        else if (shelf.Count > 0) (Badge.Text, Detail.Text, wing) = ("\uE8B7", shelf.Count.ToString(), 36);
        else
        {
            idle = true;
            if (options.Clock)
            {
                Summary.Text = DateTime.Now.ToString("t");
                // A clock takes the middle, so a pet keeps to the wings like it does beside a notch.
                if (PetChoice != null) wing = 42;
            }
        }
        double scaledWing = RestingWing(wing);
        double width = RestingBaseWidth + 2 * scaledWing;
        double barHeight = BarHeight;
        bool petShown = false;
        bool compactMedia = hasMedia && playing && ShowsTrackInIsland;
        bool company = compactMedia || timer || shelf.Count > 0;
        if (PetChoice == null)
        {
            if (petVisiting) { petVisiting = false; Pet.Leave(); }
            Pet.Hide();
        }
        else if (idle)
        {
            if (petVisiting) { petVisiting = false; Pet.Leave(); }
            bool songPlaying = hasMedia && playing;
            Pet.Home(width, barHeight, options.Clock ? scaledWing : 0, options.PetWalks, test ? false : !songPlaying && Native.IdleSeconds() > 180, songPlaying);
            petShown = true;
        }
        else if (compactMedia)
        {
            petVisiting = true;
            Pet.Visit(width, barHeight, options.PetWalks, true);
            petShown = true;
        }
        else if (company && petVisiting && !Pet.Finished)
        {
            Pet.Visit(width, barHeight, options.PetWalks, false);
            petShown = true;
        }
        else
        {
            if (petVisiting) { petVisiting = false; Pet.Leave(); }
            Pet.Hide();
        }
        double floor = petShown && Pet.FloorDown ? PetStrip : 0;
        MiniCover.ImageSource = music ? Cover.ImageSource : null;
        MiniRing.Visibility = VisibleIf(timer);
        HudBar.Visibility = VisibleIf(bar);
        Wave.Visibility = VisibleIf(music && options.ShowVisualizer);
        // The charging light pools behind the battery HUD, filling to the battery level.
        if (batteryHud && hasBattery && charging && options.LivingLight && options.LightPower)
        {
            if (test) ChargeLiquid.ShowStill(batteryLevel);
            else ChargeLiquid.Show(batteryLevel, !SystemParameters.ClientAreaAnimation);
        }
        else ChargeLiquid.Hide();
        double pad = Floating ? 10 : Math.Min(17, Math.Max(6, (width - 24) / 2));
        Compact.Height = barHeight;
        Compact.Margin = new Thickness(pad, 0, pad, 0);
        Pet.Margin = new Thickness(Floating ? 0 : 7, 0, Floating ? 0 : 7, 0);
        UpdateWave();
        ResizeIsland(width, barHeight + floor);
    }

    string battery = "";
    bool hasBattery, charging;
    double batteryLevel;
    Forms.PowerLineStatus? lastPower;
    void Refresh()
    {
        if (!expanded && !test)
        {
            var wanted = !options.OverFullscreen && Native.FullScreen(handle) ? Visibility.Hidden : Visibility.Visible;
            if (Surface.Visibility != wanted) Surface.Visibility = wanted;
        }
        if (notice != null && DateTime.UtcNow >= noticeUntil) notice = null;
        var power = Forms.SystemInformation.PowerStatus;
        hasBattery = power.BatteryChargeStatus != Forms.BatteryChargeStatus.Unknown &&
                          !power.BatteryChargeStatus.HasFlag(Forms.BatteryChargeStatus.NoSystemBattery) &&
                          power.BatteryLifePercent is >= 0 and <= 1;
        battery = hasBattery ? $"{Math.Round(power.BatteryLifePercent * 100)}%" : "";
        batteryLevel = hasBattery ? Math.Clamp(power.BatteryLifePercent, 0, 1) : 0;
        charging = power.PowerLineStatus == Forms.PowerLineStatus.Online;
        Power.Text = hasBattery ? battery + "  " : "";
        PowerIcon.Text = !hasBattery ? "\uE7F6" : charging ? "\uE945" : "\uE83F";
        PowerIcon.Foreground = charging && hasBattery ? Mint : Brushes.White;
        bool known = lastPower != null;
        if (known && lastPower != power.PowerLineStatus)
        {
            bool plugged = power.PowerLineStatus == Forms.PowerLineStatus.Online;
            PowerChanged(plugged, hasBattery);
        }
        bool low = hasBattery && !charging && power.BatteryLifePercent is > 0 and <= 0.20f;
        if (known && low && !lowBatteryWarned)
        {
            lowBatteryWarned = true;
            Moment(true);
        }
        // Starting the app on an already-low battery shouldn't glow until it crosses the line.
        if (known && (!hasBattery || charging || power.BatteryLifePercent > 0.25f)) lowBatteryWarned = false;
        else if (!known && low) lowBatteryWarned = true;
        lastPower = power.PowerLineStatus;
        UpdateFocus();
        UpdateToday();
        if (!test) RefreshMedia();
        RefreshStatus();
        RenderCompact();
    }

    // The visible pill in physical screen pixels, so the overlay's light and halo hug it.
    Rect PillDevice()
    {
        if (handle == 0 || Surface.Visibility != Visibility.Visible || Surface.ActualWidth < 4 || Surface.ActualHeight < 4)
            return Rect.Empty;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var origin = Surface.PointToScreen(new Point(0, 0));
            double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1, sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
            return new Rect(origin.X, origin.Y, Surface.ActualWidth * sx, Surface.ActualHeight * sy);
        }
        catch (InvalidOperationException) { return Rect.Empty; }
    }

    void PowerChanged(bool plugged, bool showBattery)
    {
        // Charging light runs in from the screen edge into the island; the battery appears as it lands.
        if (light == null || !options.LivingLight || !options.LightPower || light.Quiet || light.Covered)
        {
            if (showBattery) ShowHud(null, plugged ? 10.0 : 1.6);
            return;
        }
        if (plugged)
        {
            Action? arrived = showBattery ? () => { if (hasBattery) ShowHud(null, 9.5); } : null;
            if (!light.PlayPlugIn(arrived) && showBattery)
                ShowHud(null, 10.0);
        }
        else
        {
            light.PlayUnplug(null);
            if (showBattery) ShowHud(null);
        }
    }

    void Moment(bool warm)
    {
        if (light == null || !options.LivingLight || !options.LightMoments || light.Quiet || light.Covered) return;
        light.PlayGlow(warm);
    }

    WakeStyle NextWakeStyle()
    {
        switch (options.WakeStyleName)
        {
            case "ripple": return WakeStyle.Ripple;
            case "sunrise": return WakeStyle.Sunrise;
            case "rotate":
                var pick = (WakeStyle)(Math.Abs(options.WakeTurn) % 3);
                Apply(options with { WakeTurn = (options.WakeTurn + 1) % 3 });
                return pick;
            default: return WakeStyle.Silk;
        }
    }

    void OnPowerMode(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend) Dispatcher.InvokeAsync(OnSuspendLight);
        else if (e.Mode == Microsoft.Win32.PowerModes.Resume) Dispatcher.InvokeAsync(OnResumeLight);
        else if (e.Mode == Microsoft.Win32.PowerModes.StatusChange)
            Dispatcher.InvokeAsync(() => { try { Refresh(); } catch (Exception ex) { LogError(ex); } });
    }

    void OnSessionSwitch(object? sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case Microsoft.Win32.SessionSwitchReason.SessionLock:
            case Microsoft.Win32.SessionSwitchReason.ConsoleDisconnect:
            case Microsoft.Win32.SessionSwitchReason.RemoteDisconnect:
                Dispatcher.InvokeAsync(OnSuspendLight); break;
            case Microsoft.Win32.SessionSwitchReason.SessionUnlock:
            case Microsoft.Win32.SessionSwitchReason.SessionLogon:
            case Microsoft.Win32.SessionSwitchReason.ConsoleConnect:
            case Microsoft.Win32.SessionSwitchReason.RemoteConnect:
                Dispatcher.InvokeAsync(OnResumeLight); break;
        }
    }

    void OnSuspendLight()
    {
        if (light == null || !options.LivingLight || !options.LightWake) return;
        light.Cover();
    }

    void OnResumeLight()
    {
        if (light == null || !options.LivingLight || !options.LightWake) return;
        light.PlayWake(NextWakeStyle());
    }

    void PreviewWake()
    {
        if (light == null || !options.LivingLight) return;
        Dispatcher.InvokeAsync(() => light?.PlayWake(NextWakeStyle()), DispatcherPriority.Background);
    }

    void Apply(Preferences value)
    {
        options = value;
        Pet.SetKind(PetChoice);
        if (petVisiting) { petVisiting = false; Pet.Leave(); }
        if (expanded) { Pet.Hide(); ShowPlayer(); LayoutCard(); UpdateWave(); } else RenderCompact();
        Shape();
        if (light != null && (!options.LivingLight || (!options.LightWake && light.Covered))) light.Finish();
        SyncStartup();
        SchedulePetVisit(true);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(SettingsPath, System.Text.Json.JsonSerializer.Serialize(options));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Notify("Could not save settings"); }
    }

    void SyncStartup()
    {
        if (test) return;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (key == null) return;
            if (options.StartWithWindows && Environment.ProcessPath is string exe)
                key.SetValue("Veylit", $"\"{exe}\" --autostart", Microsoft.Win32.RegistryValueKind.String);
            else
                key.DeleteValue("Veylit", false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Notify("Could not change the startup setting");
        }
    }

    void OpenSettings(object sender, RoutedEventArgs e)
    {
        modal = true;
        var point = ((Button)sender).PointToScreen(new Point(0, 26));
        tray.ContextMenuStrip!.Show((int)point.X, (int)point.Y);
    }

    void Toggle() { if (expanded && pinned) Collapse(); else Expand(DefaultCard(), true); }

    void SetupTray()
    {
        var menu = new Forms.ContextMenuStrip();
        void Entry(string label, Action action, int key)
        {
            var item = menu.Items.Add(label, null, (_, _) => action());
            int id = shortcuts.Count + 1;
            if (test) return;
            if (Native.RegisterHotKey(handle, id, 0x4003, key)) shortcuts.Add(id, action);
            else item.Text += " (shortcut busy)";
        }
        Entry("Open island   Ctrl+Alt+Space", Toggle, 32);
        Entry("Quick note   Ctrl+Alt+N", () => Expand("Note", true), 'N');
        Entry("Clipboard   Ctrl+Alt+V", () => Expand("Clips", true), 'V');
        Entry("Privacy   Ctrl+Alt+P", TogglePrivacy, 'P');
        menu.Items.Add(new Forms.ToolStripSeparator());
        foreach (Look look in Enum.GetValues<Look>())
        {
            var item = new Forms.ToolStripMenuItem(look == Look.Glass ? "Liquid Glass" : look.ToString()) { Tag = look };
            item.Click += (_, _) => Apply(options with { Style = look });
            menu.Items.Add(item);
        }
        menu.Items.Add(new Forms.ToolStripSeparator());

        // Living light: the charger ribbon, wake clearing and halo.
        var livingMenu = new Forms.ToolStripMenuItem("Living light");
        var lightMaster = new Forms.ToolStripMenuItem("Living light") { Checked = options.LivingLight, CheckOnClick = true };
        lightMaster.Click += (_, _) => Apply(options with { LivingLight = lightMaster.Checked });
        livingMenu.DropDownItems.Add(lightMaster);
        livingMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        void Preview(string label, Action action)
        {
            var item = new Forms.ToolStripMenuItem(label);
            item.Click += (_, _) => action();
            livingMenu.DropDownItems.Add(item);
        }
        Preview("Charging light", () => {
            if (light == null) return;
            light.PlayPlugIn(hasBattery ? () => ShowHud(null, 9.5) : null);
        });
        Preview("Unplug light", () => light?.PlayUnplug(null));
        Preview("Warm glow", () => light?.PlayGlow(true));
        Preview("Cool glow", () => light?.PlayGlow(false));
        Preview("Preview wake", PreviewWake);
        var wakePick = new Forms.ToolStripMenuItem("Wake animation");
        var wakeChoices = new List<Forms.ToolStripMenuItem>();
        foreach (var (name, label) in new[] { ("silk", "Silk"), ("ripple", "Ripple"), ("sunrise", "Sunrise"), ("rotate", "Take turns") })
        {
            var choice = new Forms.ToolStripMenuItem(label) { Tag = name };
            choice.Click += (_, _) => Apply(options with { WakeStyleName = name });
            wakeChoices.Add(choice);
            wakePick.DropDownItems.Add(choice);
        }
        livingMenu.DropDownItems.Add(wakePick);
        livingMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        var powerLight = new Forms.ToolStripMenuItem("Charging light on plug / unplug") { Checked = options.LightPower, CheckOnClick = true };
        powerLight.Click += (_, _) => Apply(options with { LightPower = powerLight.Checked });
        livingMenu.DropDownItems.Add(powerLight);
        var wakeLight = new Forms.ToolStripMenuItem("Light on wake / unlock") { Checked = options.LightWake, CheckOnClick = true };
        wakeLight.Click += (_, _) => Apply(options with { LightWake = wakeLight.Checked });
        livingMenu.DropDownItems.Add(wakeLight);
        var momentLight = new Forms.ToolStripMenuItem("Glow for low battery") { Checked = options.LightMoments, CheckOnClick = true };
        momentLight.Click += (_, _) => Apply(options with { LightMoments = momentLight.Checked });
        livingMenu.DropDownItems.Add(momentLight);
        menu.Items.Add(livingMenu);
        menu.Items.Add(new Forms.ToolStripSeparator());

        // Now Playing: the visualizer and what browsers show while the island is closed.
        var nowMenu = new Forms.ToolStripMenuItem("Now Playing");
        var showVisItem = new Forms.ToolStripMenuItem("Show audio visualizer") { Checked = options.ShowVisualizer, CheckOnClick = true };
        showVisItem.Click += (_, _) => Apply(options with { ShowVisualizer = showVisItem.Checked });
        nowMenu.DropDownItems.Add(showVisItem);
        var stillBarsItem = new Forms.ToolStripMenuItem("Keep bars still in browsers") { Checked = options.StillBrowserBars, CheckOnClick = true };
        stillBarsItem.Click += (_, _) => Apply(options with { StillBrowserBars = stillBarsItem.Checked });
        nowMenu.DropDownItems.Add(stillBarsItem);
        var hideBrowserItem = new Forms.ToolStripMenuItem("Hide browser playback when closed") { Checked = options.HideBrowserPlayback, CheckOnClick = true };
        hideBrowserItem.Click += (_, _) => Apply(options with { HideBrowserPlayback = hideBrowserItem.Checked });
        nowMenu.DropDownItems.Add(hideBrowserItem);
        menu.Items.Add(nowMenu);

        // The pets that live in the resting island.
        var petMenu = new Forms.ToolStripMenuItem("Pet");
        var petChoices = new List<Forms.ToolStripMenuItem>();
        foreach (var (name, label) in new[] { ("", "None"), ("Cat", "Cat"), ("Dog", "Dog"), ("Wolf", "Wolf"), ("Parrot", "Parrot"), ("Bunny", "Bunny"), ("Penguin", "Penguin") })
        {
            var choice = new Forms.ToolStripMenuItem(label) { Tag = name };
            choice.Click += (_, _) => Apply(options with { PetName = name });
            petChoices.Add(choice);
            petMenu.DropDownItems.Add(choice);
        }
        petMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        var petWalksItem = new Forms.ToolStripMenuItem("Let it go for walks") { Checked = options.PetWalks, CheckOnClick = true };
        petWalksItem.Click += (_, _) => Apply(options with { PetWalks = petWalksItem.Checked });
        petMenu.DropDownItems.Add(petWalksItem);
        menu.Items.Add(petMenu);

        // Resting width and the smaller open card.
        var widthMenu = new Forms.ToolStripMenuItem("Island width");
        var widthChoices = new List<Forms.ToolStripMenuItem>();
        foreach (int pct in new[] { 35, 50, 65, 80, 100 })
        {
            var choice = new Forms.ToolStripMenuItem($"{pct}%") { Tag = pct / 100.0 };
            choice.Click += (_, _) => Apply(options with { RestingScale = pct / 100.0 });
            widthChoices.Add(choice);
            widthMenu.DropDownItems.Add(choice);
        }
        widthMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        var compactItem = new Forms.ToolStripMenuItem("Compact open size") { Checked = options.CompactIsland, CheckOnClick = true };
        compactItem.Click += (_, _) => Apply(options with { CompactIsland = compactItem.Checked });
        widthMenu.DropDownItems.Add(compactItem);
        menu.Items.Add(widthMenu);
        menu.Items.Add(new Forms.ToolStripSeparator());

        var hoverItem = new Forms.ToolStripMenuItem("Open on hover") { Checked = options.Hover, CheckOnClick = true };
        hoverItem.Click += (_, _) => Apply(options with { Hover = hoverItem.Checked });
        menu.Items.Add(hoverItem);
        var idle = new Forms.ToolStripMenuItem("Show clock when idle") { Checked = options.Clock, CheckOnClick = true };
        idle.Click += (_, _) => Apply(options with { Clock = idle.Checked });
        menu.Items.Add(idle);
        var overFullscreen = new Forms.ToolStripMenuItem("Stay visible over full-screen apps") { Checked = options.OverFullscreen, CheckOnClick = true };
        overFullscreen.Click += (_, _) => Apply(options with { OverFullscreen = overFullscreen.Checked });
        menu.Items.Add(overFullscreen);
        var startup = new Forms.ToolStripMenuItem("Start with Windows") { Checked = options.StartWithWindows, CheckOnClick = true };
        startup.Click += (_, _) => Apply(options with { StartWithWindows = startup.Checked });
        menu.Items.Add(startup);
        menu.Opening += (_, _) => {
            foreach (Forms.ToolStripItem item in menu.Items)
                if (item is Forms.ToolStripMenuItem choice && choice.Tag is Look look)
                    choice.Checked = look == options.Style;
            lightMaster.Checked = options.LivingLight;
            powerLight.Checked = options.LightPower;
            wakeLight.Checked = options.LightWake;
            momentLight.Checked = options.LightMoments;
            foreach (var choice in wakeChoices)
                choice.Checked = (string?)choice.Tag == options.WakeStyleName;
            foreach (var choice in petChoices)
                choice.Checked = string.Equals((string?)choice.Tag, options.PetName, StringComparison.OrdinalIgnoreCase);
            foreach (var choice in widthChoices)
                choice.Checked = Math.Abs((double)choice.Tag! - options.RestingScale) < 0.005;
            petWalksItem.Enabled = options.PetName.Length > 0;
            petWalksItem.Checked = options.PetWalks;
            compactItem.Checked = options.CompactIsland;
            showVisItem.Checked = options.ShowVisualizer;
            stillBarsItem.Checked = options.StillBrowserBars;
            hideBrowserItem.Checked = options.HideBrowserPlayback;
        };
        menu.Closed += (_, _) => { modal = false; if (expanded && pinned && !test) Activate(); };
        menu.Items.Add("Quit Veylit", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
        try { tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!); }
        catch (ArgumentException) { /* Use the standard application icon. */ }
        tray.Icon ??= System.Drawing.SystemIcons.Application;
        tray.Text = "Veylit — Dynamic Island (Ctrl+Alt+Space)";
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Toggle(); };
        tray.Visible = !test;
    }

    nint Messages(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case 0x0312 when shortcuts.TryGetValue((int)wParam, out var action):
                action(); handled = true; break;
            // Internal preview hooks (WM_APP + n) so the lights can be exercised without touching the mouse.
            case 0x8001:
                if (light != null) light.PlayPlugIn(hasBattery ? () => ShowHud(null, 9.5) : null);
                handled = true; break;
            case 0x8002: light?.PlayUnplug(null); handled = true; break;
            case 0x8003: light?.PlayGlow(true); handled = true; break;
            case 0x8004: light?.PlayGlow(false); handled = true; break;
            case 0x8005:
                if (light != null) light.PlayWake(NextWakeStyle());
                handled = true; break;
            case 0x8006: light?.Cover(); handled = true; break;
            case 0x031D: ReadClipboard(); break;
            case 0x020E: // WM_MOUSEHWHEEL — two-finger horizontal touchpad swipe / tilted wheel
                if (expanded && !privacy)
                {
                    var now = DateTime.UtcNow;
                    if (now < hWheelCooldown) { handled = true; break; }
                    if ((now - hWheelLast).TotalMilliseconds > 300) hWheelAccum = 0;
                    hWheelLast = now;
                    short delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
                    hWheelAccum += delta;
                    if (Math.Abs(hWheelAccum) >= 80)
                    {
                        StepTab(hWheelAccum > 0 ? 1 : -1);
                        hWheelAccum = 0;
                        hWheelCooldown = now.AddMilliseconds(260);
                    }
                    handled = true;
                }
                break;
            case 0x007E: // WM_DISPLAYCHANGE
            case 0x02E0: // WM_DPICHANGED
                Dispatcher.InvokeAsync(Center); break;
        }
        return 0;
    }
}

static class Native
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct Point { public int X, Y; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct LastInputInfo { public uint Size, Time; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetLastInputInfo(ref LastInputInfo info);

    // Seconds since the last keyboard or mouse input, so a pet can curl up while you're away.
    public static double IdleSeconds()
    {
        try
        {
            var info = new LastInputInfo { Size = (uint)System.Runtime.InteropServices.Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return 0;
            return Math.Max(0, (Environment.TickCount - (int)info.Time) / 1000.0);
        }
        catch (Exception) { return 0; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool GetWindowRect(nint hwnd, out Rect bounds);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int GetClassName(nint hwnd, System.Text.StringBuilder name, int count);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool IsWindowVisible(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool IsIconic(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern nint MonitorFromPoint(Point point, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetDpiForWindow(nint hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    // Shell surfaces and screenshot/switch overlays can cover the whole screen too;
    // they should never make the island think a full-screen app is running.
    static readonly System.Collections.Generic.HashSet<string> NotApps = new(StringComparer.Ordinal)
    {
        "WorkerW", "Progman", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "ForegroundStaging",
        "XamlExplorerHostIslandWindow", "MultitaskingViewFrame", "TaskListThumbnailWnd",
        "XamlWindow", "EdgeUiInputTopWndClass", "NativeHWNDHost", "DV2ControlHost"
    };

    public static bool FullScreen(nint island)
    {
        nint window = GetForegroundWindow();
        if (window == 0 || window == island || !IsWindowVisible(window) || IsIconic(window) ||
            !GetWindowRect(window, out var rect)) return false;
        var display = Forms.Screen.PrimaryScreen;
        if (display == null) return false;
        var screen = display.Bounds;
        const int slack = 2;
        // A true full-screen window sits flush on the monitor. A maximized window keeps an
        // invisible resize border a few pixels outside it, so it must not hide the island.
        if (rect.Left < screen.Left - slack || rect.Top < screen.Top - slack ||
            rect.Right > screen.Right + slack || rect.Bottom > screen.Bottom + slack ||
            rect.Left > screen.Left + slack || rect.Top > screen.Top + slack ||
            rect.Right < screen.Right - slack || rect.Bottom < screen.Bottom - slack) return false;
        GetWindowThreadProcessId(window, out uint processId);
        if (processId == (uint)Environment.ProcessId) return false;
        var name = new System.Text.StringBuilder(256);
        GetClassName(window, name, name.Capacity);
        return !NotApps.Contains(name.ToString());
    }

    // Centre the window on the primary monitor using physical pixels for x/y.
    public static bool CenterTop(nint window, double width)
    {
        if (window == 0) return false;
        try
        {
            var info = new MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<MonitorInfo>() };
            nint monitor = MonitorFromPoint(new Point { X = 0, Y = 0 }, 1 /* MONITOR_DEFAULTTOPRIMARY */);
            if (monitor == 0 || !GetMonitorInfo(monitor, ref info)) return false;
            uint dpi = GetDpiForWindow(window);
            if (dpi == 0) dpi = 96;
            int pixels = (int)Math.Round(width * dpi / 96.0);
            int x = info.Monitor.Left + (info.Monitor.Right - info.Monitor.Left - pixels) / 2;
            return SetWindowPos(window, 0, x, info.Monitor.Top, 0, 0, 0x0001 | 0x0004 | 0x0010 /* NOSIZE, NOZORDER, NOACTIVATE */);
        }
        catch (Exception) { return false; }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool AllowSetForegroundWindow(int processId);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool RegisterHotKey(nint window, int id, int modifiers, int key);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool UnregisterHotKey(nint window, int id);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool AddClipboardFormatListener(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool RemoveClipboardFormatListener(nint window);
}
