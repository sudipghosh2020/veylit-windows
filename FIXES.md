# Veylit Windows — fixes applied (v0.5.0)

The fixed app is `dist\Veylit.exe` (single-file, self-contained, win-x64). It is already running.
Source is in `windows\`; the .NET 10 SDK used to build it is in `tools\dotnet\`.

## How to use it

- It starts with Windows (tray option "Start with Windows" is on and the Run key points to
  `dist\Veylit.exe`). You can also launch it from the Start Menu ("Veylit").
- Hover the pill at the top centre to open the island, click it to pin it, press Esc to close.
- `Ctrl+Alt+Space` opens/closes the island, `Ctrl+Alt+N` quick note, `Ctrl+Alt+V` clipboard,
  `Ctrl+Alt+P` privacy mode.
- Right-click the Veylit tray icon for style (Notch / Liquid Glass / Floating), hover, clock,
  "Stay visible over full-screen apps", **Living light** previews/settings, **Now Playing**
  options, a **Pet** picker (Cat/Dog/Wolf/Parrot/Bunny/Penguin), **Island width**, and Quit.
- Living light plays automatically when you plug in or unplug the charger, on wake/unlock
  (Silk, Ripple, Sunrise, or Take turns), and glows softly around the island when the battery
  drops to 20% or below. To see it immediately, open the tray menu → **Living light** →
  Charging light / Unplug light / Warm glow / Cool glow / Preview wake, or choose a wake style.
- Do not launch the old `F:\Veylit-win-x64-2.exe`; that is the unfixed preview build. If
  Veylit is already running, launching the old exe simply exits without affecting it.

## What was fixed

- **Island vanishing for a second at a time.** The old full-screen detector compared the
  foreground window against a DPI-mismatched screen size and hid the island for any
  full-screen-sized window, including task switcher, screenshot tool overlays and shell
  surfaces. It now compares physical pixels with a small tolerance, ignores overlays/shell
  windows, and only hides for real full-screen apps. Added a tray option
  **"Stay visible over full-screen apps"**.
- **Hover stopped working until you pressed Ctrl+Alt+Space.** Once the island had been hidden
  by the false full-screen detection, hovering could no longer bring it back. The detector
  now restores a hidden island immediately when the full-screen app goes away.
- **Island off-centre on scaled or multi-monitor setups.** Placement now uses physical
  monitor coordinates and the monitor that actually owns the top-centre origin.
- **Launching Veylit a second time did nothing.** A second launch now wakes the running copy
  and opens the island so you can see it is alive, instead of silently exiting.
- **First run gave no feedback if the tray icon was hidden.** A one-time tray notification
  explains hover / Ctrl+Alt+Space / right-click menu.
- **Tray menu additions:** "Stay visible over full-screen apps" and "Start with Windows".
- **Crash/error logging** to `%LOCALAPPDATA%\Veylit\error.log` plus the one-second refresh
  loop is now guarded so a single media/volume hiccup cannot kill the app.
- **Media metadata:** handles tracks with an artist but no title, cleans newlines and avoids
  duplicated album text.
- **Smoke test** made tolerant to 1px WPF layout rounding (it previously failed on this
  machine's 125% DPI even on the stock source).

## v0.4.0 — Living light and glass edge

Ported the Mac **Living light** renderer (`upstream/src/LivingLight.swift`) to Windows as a
click-through, never-activated overlay that sits just under the island and only exists during a
reaction:

- **Charging light:** the ribbon runs up both screen edges, around the corners and along the top
  into the island (three braided threads, pearl core, drifting specks), lands with a splash ring
  and halo, and the battery HUD appears as it arrives. Unplug runs the warm amber ribbon back
  out with embers. The exact Mac timings (plug 1.45 s, unplug 0.9 s, glow 0.9 s, wake 1.15–1.35 s)
  and colours are used; wake/charging styles are rendered from a CPU port of the Metal shader.
- **Wake / opening light:** on resume or session unlock the dark veil clears with **Silk**
  (navy cloth folds drawn up through the island with an iridescent hem), **Ripple** (expanding
  film ring) or **Sunrise** (horizon arc and sun rising), ending in the island halo. Lock/suspend
  puts the dark veil up so the desktop doesn't flash before the animation.
- **Moment glow:** soft amber/cool halo around the island for low battery (and tray preview).
- **Settings/tray:** master toggle, charging light, light on wake/unlock, low-battery glow,
  wake style picker (including Take turns), and previews. Saved in `settings.json` alongside
  existing preferences (old settings files keep working).
- **Liquid Glass:** diagonal sheen and top-left highlight layers plus a brighter, crisp rim
  stroke for expanded/peeking glass and Floating, matching the Mac black-glass recipe.
- **Quit fix:** the overlay window is closed when the island closes, so quitting Veylit doesn't
  leave a hidden process behind.
- Smoke test now renders and checks Living light frames (plug-in, arrival, unplug, glow, silk,
  ripple, sunrise) to `Light*.png`; 28 snapshots total.

## v0.5.0 — Pets, narrower island, compact open size, Now Playing options

The remaining Mac parity features, all in the tray menu and persisted in `settings.json`:

- **Pets:** pick None / Cat / Dog / Wolf / Parrot / Bunny / Penguin under **Pet**. The pet lives
  in the resting island, sits beside the clock when one is shown, curls up asleep after three
  idle minutes, and — while music, a timer or the shelf has the island — drops a floor strip and
  walks underneath (dancing to music). "Let it go for walks" (on by default) also lets it wander
  at home. Ported from `Pets.swift`/`PetArt.swift` including gaits, tricks and the visit script.
- **Island width:** 35%–100% slider for the resting island (never narrower than a pet needs to
  turn), plus **Compact open size**: smaller expanded card (472px wide), smaller peek strip and
  a trimmed player top row.
- **Now Playing:** "Show audio visualizer" hides the bars everywhere; "Keep bars still in
  browsers" freezes them for browser playback; "Hide browser playback when closed" keeps browser
  tracks out of the compact island and the peek strip (opening the island still shows them).

## Website (`docs/`)

A static download site lives in `docs/` (no build step). It serves Veylit v0.5.0
executables for Windows x64 and ARM64 straight from `docs/downloads/`, so the download
buttons work on any static host, including `python -m http.server` locally. On GitHub
Pages the download links automatically upgrade to a newer published GitHub release once
one exists with the same or higher version; set `data-owner`, `data-repo` and
`data-version` on `<body>` in `docs/index.html` when publishing from a different repo or
after cutting a new build.

To publish: push the repo to GitHub, then either enable **Settings → Pages → Source:
GitHub Actions** (the `Website` workflow deploys `docs/` on every push to `main`), or
choose **Deploy from a branch → /docs**. The Windows build workflow now lives at
`.github/workflows/windows.yml`, and the site's Pages workflow is
`.github/workflows/pages.yml`.

Preview locally:

```powershell
python -m http.server 4173 --bind 127.0.0.1 --directory docs
# open http://127.0.0.1:4173/
```

## Rebuild

```powershell
.\tools\dotnet\dotnet.exe publish .\windows -c Release -r win-x64 --self-contained -o .\dist
.\dist\Veylit.exe --smoke-test
```
