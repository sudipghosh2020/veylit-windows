using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Veylit;

public partial class Island
{
    // Exercise the published WPF executable on Windows without using personal data.
    async void RunSmokeTest()
    {
        try
        {
            clock.Stop();
            void Check(bool value, string message)
            {
                if (!value) throw new InvalidOperationException(message);
            }
            void Snapshot(string name)
            {
                UpdateLayout();
                var bitmap = new RenderTargetBitmap(580, 340, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(this);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(name + ".png");
                png.Save(file);
            }

            // Let WPF run a real interrupted transition before taking deterministic snapshots.
            testMotion = true;
            Expand("Player", true);
            await System.Threading.Tasks.Task.Delay(100);
            Collapse();
            await System.Threading.Tasks.Task.Delay(750);
            testMotion = false;
            ++generation;
            hasMedia = false;
            Cover.ImageSource = null;
            notice = null;
            Collapse();
            Snapshot("Compact");
            Check(Math.Abs(Surface.ActualWidth - 194) < 1 && Math.Abs(Surface.ActualHeight - 24) < 1 && Summary.Text == "",
                $"Idle dimensions: w={Surface.ActualWidth} h={Surface.ActualHeight} summary='{Summary.Text}'");
            Check(tray.Icon != null && tray.ContextMenuStrip != null, "Tray setup");
            _ = Native.FullScreen(handle);
            hasMedia = playing = true;
            Track.Text = "Golden Hour";
            Artist.Text = "June Harbor  ·  Long Weekend";
            var cover = new DrawingGroup();
            using (var dc = cover.Open())
            {
                dc.DrawRectangle(new LinearGradientBrush(Colors.Orange, Colors.Crimson, 45), null, new Rect(0, 0, 60, 60));
                dc.DrawEllipse(Brushes.MistyRose, null, new Point(36, 25), 10, 10);
            }
            Cover.ImageSource = new DrawingImage(cover);
            accent = Brushes.Orange;
            RenderCompact();
            Check(Wave.IsVisible && Wave.Children.Count == 4, "Playback animation");
            Snapshot("Music");
            PeekTrack();
            Snapshot("Peek");
            Check(Peek.IsVisible && Math.Abs(Surface.ActualHeight - 84) < 1.5, $"Track peek: {Surface.ActualHeight}");
            peekUntil = DateTime.MinValue;
            RenderCompact();
            Check(!Peek.IsVisible && Wave.IsVisible, "Track peek expiry");
            Expand("Player", true);
            length = TimeSpan.FromSeconds(213);
            Timeline.Value = 87.0 / 213;
            ShowPosition();
            Volume.Value = 65;
            PlayGlyph.Data = Geometry.Parse("M0,0 H6 V20 H0 Z M13,0 H19 V20 H13 Z");
            Snapshot("NowPlaying");
            Check(Math.Abs(Surface.ActualWidth - 514) < 1.5 && Math.Abs(Surface.ActualHeight - 202) < 1.5,
                $"Player dimensions: {Surface.ActualWidth}x{Surface.ActualHeight}");
            Check(Elapsed.Text == "1:27" && RemainingTime.Text == "−2:06", "Timeline");
            Check(Tabs.ActualWidth + DevicesButton.ActualWidth + 120 < Expanded.Width, "Header overflow");
            hasMedia = playing = false;
            Cover.ImageSource = null;
            Collapse();
            ShowHud(60);
            Snapshot("Volume");
            Check(HudBar.IsVisible && Math.Abs(HudFill.Width - 20.4) < .001, "Volume HUD");
            hudUntil = DateTime.MinValue;
            foreach (RadioButton tab in Tabs.Children)
            {
                tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(expanded && card == (string)tab.Tag && ((FrameworkElement)FindName(card)).IsVisible, "Tab failed");
                if (card == "Today")
                {
                    SetAlarm(this, new RoutedEventArgs());
                    Check(alarm > DateTime.Now, "Alarm not scheduled");
                    alarm = DateTime.Now.AddSeconds(-1);
                    UpdateToday();
                    Check(ringing && DefaultCard() == "Today", "Alarm missing");
                    SetAlarm(this, new RoutedEventArgs());
                    Check(!ringing && alarm == null, "Alarm not dismissed");
                }
                if (card == "Clips")
                {
                    for (int i = 0; i < 23; i++) Remember("Sample " + i);
                    Remember("Sample 20");
                    Search.Text = "SAMPLE 20";
                    Check(Copies.Children.Count == 1, "Clipboard search");
                    Search.Clear();
                    Check(history.Count == 20 && history[0] == "Sample 20", "Clipboard bounds");
                }
                if (card == "Shelf")
                {
                    Snapshot("EmptyShelf");
                    AddPaths(new[] { "report.pdf", "Report.pdf", "Photo.jpg" });
                    Check(shelf.Count == 2, "Duplicate shelf entry");
                }
                Snapshot(card);
            }
            Expand("Devices", true);
            Snapshot("Devices");
            Expand("Help", true);
            Snapshot("Help");
            Expand("FocusCard", true);
            var click = new RoutedEventArgs(Button.ClickEvent);
            Minutes.Text = "0";
            StartFocus(this, click);
            Check(!running, "Zero duration accepted");
            Preset(new Button { Tag = "15" }, click);
            ToggleAwake(this, click);
            Check(awake && running && !Status.IsVisible, "Focus preset");
            end = DateTime.UtcNow.AddMinutes(9);
            UpdateFocus();
            Snapshot("Timer");
            Collapse();
            Check(MiniRing.IsVisible && Detail.Text == Countdown.Text, "Compact timer");
            Snapshot("MiniTimer");
            Expand("FocusCard", true);
            StartFocus(this, click);
            Check(!awake && paused && !running, "Pause");
            AddMinutes(this, click);
            Check(duration.TotalMinutes == 20 && remaining.TotalMinutes > 13, "Extend");
            StartFocus(this, click);
            Check(running && !paused, "Resume");
            end = DateTime.UtcNow.AddSeconds(-1);
            UpdateFocus();
            Check(finished && !running, "Completion");
            ResetFocus(this, click);
            Check(!finished && Countdown.Text == "15:00", "Reset");
            notice = null;
            Expand("Note", true);
            Editor.Text = "Remember the milk";
            SaveNote();
            Check(File.ReadAllText(NotePath) == Editor.Text, "Note did not save");
            Snapshot("Note");
            TogglePrivacy();
            Check(!Editor.IsVisible && Private.IsVisible, "Private content visible");
            Snapshot("Private");
            Collapse();
            Check(Summary.Text == "\uED1A" && Compact.IsVisible, "Compact privacy");
            TogglePrivacy();
            Apply(options with { Style = Look.Floating });
            Snapshot("Floating");
            Check(Math.Abs(Surface.ActualHeight - 18) < 1.5 && Math.Abs(Surface.Margin.Top - 3) < 0.01,
                $"Floating position: {Surface.ActualHeight} {Surface.Margin.Top}");
            Expand("FocusCard", true);
            Snapshot("FloatingOpen");
            Apply(options with { Style = Look.Glass });
            Snapshot("Glass");
            Check(Shell.Fill is LinearGradientBrush && File.Exists(SettingsPath), "Glass settings");

            // The charge light pools behind the battery HUD, filling to the battery level.
            Collapse();
            Apply(options with { Style = Look.Notch });
            hasBattery = true; charging = true; batteryLevel = .64; battery = "64%";
            PowerIcon.Text = "\uE945"; PowerIcon.Foreground = Mint;
            hudVolume = null; hudUntil = DateTime.UtcNow.AddSeconds(1.6);
            RenderCompact();
            Check(ChargeLiquid.IsVisible, "Charge liquid visible");
            Snapshot("ChargeLiquid");
            hasBattery = charging = false; battery = ""; batteryLevel = 0;
            hudUntil = DateTime.MinValue;
            RenderCompact();
            Check(!ChargeLiquid.IsVisible, "Charge liquid hides");

            // Pets from the Mac app: each draws at home in the resting island and behaves in its own way.
            shelf.Clear();
            ShowFiles();
            Pet.Still = true;
            Apply(options with { Style = Look.Notch, Clock = false, PetName = "Cat", PetWalks = true, RestingScale = 1.0 });
            UpdateLayout();
            Check(Pet.IsVisible && Pet.Kind == PetKind.Cat && Math.Abs(Surface.ActualWidth - 194) < 1.5,
                $"Pet at home: visible={Pet.IsVisible} kind={Pet.Kind} w={Surface.ActualWidth}");
            Snapshot("PetCat");
            foreach (PetKind kind in Enum.GetValues<PetKind>())
            {
                Apply(options with { PetName = kind.ToString() });
                Pet.StepForSnapshot(0.45);
                Check(Pet.IsVisible && Pet.Kind == kind, $"Pet {kind}");
                Snapshot("Pet" + kind);
            }
            Check(Pet.Finished == false && !Pet.FloorDown, "Resting pet stays in the bar");

            // Width slider and clock: narrower resting island, wider wings for a pet beside the clock.
            Apply(options with { PetName = "", Clock = false, RestingScale = 0.5 });
            UpdateLayout();
            Check(Math.Abs(Surface.ActualWidth - (108 + 14)) < 1.5, $"Narrow island: {Surface.ActualWidth}");
            Snapshot("NarrowIsland");
            Apply(options with { PetName = "Cat", RestingScale = 1.0, Clock = false });
            Pet.StepForSnapshot(2.2);
            Snapshot("PetWalk");
            Apply(options with { PetName = "Cat", RestingScale = 0.0 });
            UpdateLayout();
            Check(Math.Abs(Surface.ActualWidth - (96 + 14)) < 1.5, $"Narrow pet island: {Surface.ActualWidth}");
            Apply(options with { PetName = "Cat", RestingScale = 1.0, Clock = true });
            UpdateLayout();
            Check(Math.Abs(Surface.ActualWidth - (180 + 84 + 14)) < 1.5, $"Pet clock wings: {Surface.ActualWidth}");
            Snapshot("PetClock");
            Apply(options with { Clock = false, PetName = "", RestingScale = 1.0 });

            // A pet visits while music has the island, walking under it in a taller strip.
            hasMedia = playing = true;
            Track.Text = "Golden Hour";
            Artist.Text = "June Harbor";
            browser = false;
            Apply(options with { PetName = "Dog", PetWalks = true });
            petVisiting = true;
            RenderCompact();
            Check(Pet.IsVisible && Pet.Visiting, "Visiting pet on stage");
            Pet.StepForSnapshot(2.2);
            UpdateLayout();
            Check(Pet.FloorDown && Surface.ActualHeight > 40, $"Pet walkway: floor={Pet.FloorDown} h={Surface.ActualHeight}");
            Snapshot("PetVisit");
            Pet.StepForSnapshot(12.0);
            Check(Pet.IsVisible && Pet.Visiting && Pet.FloorDown, "Music pet keeps dancing on the walkway");
            hasMedia = playing = false;
            running = true;
            RenderCompact();
            UpdateLayout();
            Pet.StepForSnapshot(12.0);
            RenderCompact();
            UpdateLayout();
            Check(!Pet.IsVisible && Math.Abs(Surface.ActualHeight - 24) < 1.5, "Visit ends and the strip closes");
            running = false;
            hasMedia = playing = true;
            Apply(options with { PetName = "" });

            // Now Playing: visualizer toggles and browser playback hiding.
            Apply(options with { ShowVisualizer = false });
            Check(!Wave.IsVisible && Wave.Children.Count == 0, "Visualizer hidden");
            Apply(options with { ShowVisualizer = true, StillBrowserBars = true });
            browser = true;
            RenderCompact();
            Check(Wave.IsVisible && Wave.Children.Count == 4, "Browser bars");
            Apply(options with { HideBrowserPlayback = true });
            Check(!Wave.IsVisible && Compact.IsVisible && !Peek.IsVisible, "Browser playback hidden");
            PeekTrack();
            Check(!Peek.IsVisible, "Hidden browser does not peek");
            browser = false;
            RenderCompact();
            Check(Wave.IsVisible, "Other players still show while closed");
            Apply(options with { CompactIsland = true, HideBrowserPlayback = false, StillBrowserBars = false });
            PeekTrack();
            Snapshot("PeekSmall");
            Check(Math.Abs(Surface.ActualWidth - 334) < 1.5, $"Compact peek width: {Surface.ActualWidth}");
            peekUntil = DateTime.MinValue;
            RenderCompact();
            Expand("Player", true);
            UpdateLayout();
            Check(Math.Abs(Surface.ActualWidth - 486) < 1.5 && Math.Abs(Surface.ActualHeight - 180) < 1.5,
                $"Compact open size: {Surface.ActualWidth}x{Surface.ActualHeight}");
            Snapshot("CompactOpen");
            Collapse();
            Apply(options with { CompactIsland = false });
            hasMedia = playing = false;
            browser = false;
            Cover.ImageSource = null;
            Apply(options with { PetName = "", Clock = false, RestingScale = 1.0, ShowVisualizer = true });

            // Living light frames, rendered over a mock desktop so the edges, halo and wake clearings are visible.
            void LightSnapshot(string name, LightReaction reaction, WakeStyle wake, bool warm, double t)
            {
                const double W = 768, H = 432;
                double sc = Math.Min(W / 1536.0, H / 864.0);
                var size = new Size(W, H);
                var pill = new Rect((W - 194 * sc) / 2, 0, 194 * sc, 24 * sc);
                double rail = LightArt.RailLength(W, H, pill, sc, false);
                var frame = LightScore.Apply(reaction, wake, warm, t, rail);
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    var wall = new LinearGradientBrush(System.Windows.Media.Color.FromRgb(32, 44, 68),
                        System.Windows.Media.Color.FromRgb(12, 15, 24), 90);
                    dc.DrawRectangle(wall, null, new Rect(size));
                    if (reaction == LightReaction.Wake) LightArt.DrawWake(dc, size, pill, frame, wake);
                    else LightArt.DrawPower(dc, size, pill, frame);
                }
                var bitmap = new RenderTargetBitmap((int)W, (int)H, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(name + ".png");
                png.Save(file);
            }
            var arrival = LightScore.Apply(LightReaction.PlugIn, WakeStyle.Silk, false, 0.6, 900);
            Check(arrival.PlugA > 0 && arrival.HitA > 0 && arrival.Halo > 0, "Light timeline at arrival");
            var covered = LightScore.Apply(LightReaction.Wake, WakeStyle.Silk, false, 0.001, 900);
            Check(covered.WakeOn && covered.Wake < 0.01, "Wake timeline starts dark");
            LightSnapshot("LightPlugIn", LightReaction.PlugIn, WakeStyle.Silk, false, 0.40);
            LightSnapshot("LightArrival", LightReaction.PlugIn, WakeStyle.Silk, false, 0.62);
            LightSnapshot("LightUnplug", LightReaction.Unplug, WakeStyle.Silk, false, 0.18);
            LightSnapshot("LightGlow", LightReaction.Glow, WakeStyle.Silk, true, 0.42);
            LightSnapshot("LightSilk", LightReaction.Wake, WakeStyle.Silk, false, 0.55);
            LightSnapshot("LightRipple", LightReaction.Wake, WakeStyle.Ripple, false, 0.48);
            LightSnapshot("LightSunrise", LightReaction.Wake, WakeStyle.Sunrise, false, 0.55);

            File.Delete(SettingsPath);
            File.Delete(NotePath);
            Directory.Delete(folder);
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText("smoke-error.txt", ex.ToString());
            Application.Current.Shutdown(1);
        }
    }
}
