# Veylit Windows

The Windows port of [Veylit](https://github.com/aritradutta-dev/veylit) — the island at the top of your screen. A native WPF app for Windows 11 and Windows 10 (2004+) on x64 and ARM64, with no installer, no account and no telemetry.

**Website & downloads:** <https://sudipghosh2020.github.io/veylit-windows/>  
**Releases:** <https://github.com/sudipghosh2020/veylit-windows/releases>

## Download

- [Veylit Windows for Intel / AMD (x64)](https://github.com/sudipghosh2020/veylit-windows/releases/latest/download/Veylit-win-x64.exe)
- [Veylit Windows for ARM64](https://github.com/sudipghosh2020/veylit-windows/releases/latest/download/Veylit-win-arm64.exe)

The app is a single self-contained executable (~78 MB) with .NET and NAudio included. It is unsigned, so Windows SmartScreen may ask for confirmation on first run.

## Features are

- **Now Playing** — follows the Windows media session with artwork, seek, volume and visualizer bars. Tray options hide the visualizer, keep browser bars still, or keep browser playback off the closed island.
- **Living light** — charging/unplugging ribbons run along the screen edge into the island, wake/unlock clearings (Silk, Ripple, Sunrise), and a low-battery glow. Ported from the Mac renderer.
- **Pets** — Cat, Dog, Wolf, Parrot, Bunny and Penguin live in the resting island, nap while you are away, and walk under music, timers and the shelf.
- **Liquid Glass** — Notch, Liquid Glass and Floating looks, a resting-width slider and a compact open size.
- **Focus & Today** — presets and custom timers with pause/resume/extend, keep-awake, and a local alarm.
- **Clips, Shelf, Note, Drop** — clipboard history, a temporary file shelf, a plain-text note and Windows Share.
- **Shortcuts** — `Ctrl+Alt+Space` toggle, `Ctrl+Alt+N` note, `Ctrl+Alt+V` clips, `Ctrl+Alt+P` privacy, `Esc` close.

Full usage notes are in [`windows/README.md`](windows/README.md); the development/parity changelog is in [`FIXES.md`](FIXES.md).

## Website

The static download site lives in [`docs/`](docs/) and is published with GitHub Pages (`.github/workflows/pages.yml`). Download buttons use the latest GitHub release, with a local `docs/downloads/` fallback for offline previews.

Preview locally:

```powershell
python -m http.server 4173 --bind 127.0.0.1 --directory docs
# open http://127.0.0.1:4173/
```

## Build from source

Requires the .NET 10 SDK on Windows:

```powershell
dotnet publish windows -c Release -r win-x64 --self-contained -o dist
Start-Process .\dist\Veylit.exe
```

Run the UI smoke test from an empty working directory to generate screenshots and check the build:

```powershell
.\dist\Veylit.exe --smoke-test
```

The Windows workflow (`.github/workflows/windows.yml`) publishes both x64 and ARM64 builds on pushes to `main` and attaches them to a draft release on `windows-v*` tags.

## Project layout

- `windows/` — WPF application source
- `docs/` — download website (GitHub Pages)
- `.github/workflows/` — Windows build/release and Pages deployment
- `FIXES.md` — what was fixed and added in each version

## License

Veylit is MIT licensed. See [`LICENSE`](LICENSE). NAudio.Core and NAudio.Wasapi 2.2.1 are MIT licensed, © Mark Heath 2023.
