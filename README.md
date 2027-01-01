# Catch Me If Iru Can 🐾

A tiny desktop pet: **Iru**, a one-year-old seal-point Siamese cat, lives on your screen and
chases your mouse cursor around.

![Iru the Siamese desktop pet](media/iru-demo.gif)

*One loop, every trick: chase → sniff the cursor → paw swipe → groom → belly rubs → zoomies →
stalk & pounce → nap (Zzz) → wake-up stretch → scratch the screen while you drag → sit & purr.*

![Iru chasing the cursor on the desktop](media/screenshot.png)

Windows and Linux · free & open source (MIT) · no account, no telemetry, no installer

---

## What she does

- **Chases your cursor** across the screen — side view while running sideways, top-down view when
  you move the pointer straight up or down, always facing where you are.
- **Sits just to the left-below the cursor** when she catches it (so she never sits on top of the
  text you are selecting).
- **Sniffs the cursor** for two seconds when she arrives, nose right up against the pointer.
- When she is resting she randomly **grooms her paws**, **swipes at the cursor**, **rolls on her
  back** for belly rubs (hover her belly for purr hearts), does **zoomies** across the screen,
  **stalks** a still cursor and pounces, or curls up and **naps with Zzz** after a while.
- Hold the **left mouse button** (drag / select text) and she **stands up and scratches the
  screen** with you, raking her paws like she is scratching at a glass door.
- **Dances when music plays** 🎩 — she listens to the PC's own playback audio, works out whether
  it is music (a steady beat) or just a movie / dialog / explosions (no beat, lots of gaps), and
  only dances to music: a Michael Jackson routine with a tiny fedora and one white glove —
  a long, slow **moonwalk** (8 strides sliding backwards), then a **spin in place balanced on one
  toe** (a pirouette on a single toe), then the **frozen tip-toe pose** from *Billie Jean*
  (leaning forward, head bowed, gloved paw on the fedora brim), then the **anti-gravity lean**
  from *Smooth Criminal* (feet flat, whole body tilted forward like a plank) — then she **turns
  around and moonwalks back the other way**, over and over for as long as the music plays, while
  little ♪ notes float up. Silent for films. Turn it off in
  Settings (no audio capture then).
- Hover over her and she purrs (little hearts).
- Lives in the **system tray**: size, speed, nap delay, playful swipes, antics, start with
  Windows. Double-click the exe again does nothing — she is a single-instance pet.

## Install

### Windows (10 / 11, 64-bit)

1. Download **`Iru.exe`** from the [latest release](../../releases/latest).
2. Run it. It is a single self-contained file — the sprites and the icon are inside the exe,
   nothing else to install, no admin rights needed.
3. SmartScreen may say "Windows protected your PC" (the exe is not code-signed):
   **More info → Run anyway**.
4. A tray icon appears (tooltip: *Iru is ready!!!*) and a little balloon says hello.
   Right-click the tray icon → **Settings…** → tick **Start with Windows** if you want her
   every day.

Settings are stored in `%LOCALAPPDATA%\Iru\settings.json`; the tray's *Start with Windows*
writes `HKCU\...\Run\Iru`. Her default height is 80 px — change it in Settings.

### Linux (X11)

```bash
tar xzf Iru-linux-v1.0.0.tar.gz      # or git clone this repo and use linux/
cd linux
pip install PySide6 numpy            # once (or: sudo apt install python3-pyside6 python3-numpy)
python3 iru.py
```

Dancing on Linux listens to the playback monitor through `parec` (shipped with PulseAudio and
PipeWire, `pulseaudio-utils` package) and needs `numpy`; if either is missing everything else
still works, she just doesn't dance (`--no-dance` turns it off explicitly).

- **X11 session required.** Wayland does not let normal apps read the global pointer position,
  so on a Wayland/KDE/GNOME-Wayland session she cannot see where your cursor is. Log into an
  Xorg/X11 session (KDE and GNOME both offer one on the login screen) and she works.
- Options: `python3 iru.py --size 80 --speed 100 --nap 40`, `--no-antics`, `--no-playful`,
  `--no-dance`, `--tray-off`, `--version`.
- Tray icon: **Pause / Resume**, **Size** (Small / Normal / Large / Huge), **Quit**.
- She needs the `sprites/` folder next to `iru.py`.

## What she cannot do

- She does not climb on windows, steal your files, or send anything anywhere. She is a cat.

## Settings (Windows)

| Setting | What it does |
|---|---|
| **Cat size** | height in px (40–400, default 80) |
| **Speed** | chase speed in percent (40–250, default 100) |
| **Nap after** | seconds of a still cursor before she curls up asleep (5–3600, default 40) |
| **Playful paw swipes** | random bat at the cursor while resting |
| **Extra antics** | naps, belly-up, zoomies, stalking, zoomies and screen scratching |
| **Dance to music** | listen to playback audio and dance to music (beat detection; still for movie audio) |
| **Only on the desktop** | when on, she is drawn behind all windows (on the wallpaper only) |
| **Start with Windows** | adds her to your login |
| **Pause** | she freezes where she is |

## Build from source

**Windows** (needs only the in-box .NET Framework compiler — no SDK, no Visual Studio):

```bat
cd windows
build.bat        & rem produces Iru.exe with sprites + icon embedded
```

**Linux**: it is pure Python — edit `linux/iru.py` and run it.

## Project layout

```
linux/      iru.py — the PySide6 pet, sprites/ (the 35 frames), test_headless.py (smoke test)
windows/    Program.cs — the single-file C# WinForms pet, sprites/, cat.ico, build.bat
media/      iru-demo.gif (the scenario), screenshot.png
tools/      make_demo_gif.py — rebuilds the demo GIF and screenshot from the sprites
.github/    CI: builds Iru.exe on Windows and checks the Linux script on every push
```

## License

MIT — see [LICENSE](LICENSE). Do whatever you like with her; just do not be mean to cats.

*Iru is a real cat. She does not know about this app and she already does all of the above for
free.*
