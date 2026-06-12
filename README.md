# avp — Alien vs Predator pomodoro timer

A Windows system-tray pomodoro timer. Work for 25 minutes; when the break
starts, a pixel-art Alien stalks in from the left edge of the screen and a
Predator walks in from the right. They brawl in the center of your taskbar
for the 5-minute break — lunges, wrist-blade slashes, pounces, glowing green
blood — and the fight ends with one of two random finishers: the Alien fires
its telescoping inner jaw through the Predator's bio-mask, or the Predator
locks on with its triple targeting laser and vaporizes the Alien's head with
a plasma-caster bolt. The winner then drags the corpse off-screen. The
overlay is click-through, so it never blocks your taskbar.

The characters are RGBA PNGs in `assets/` (copied next to the exe). The
current set is real frames from Capcom's licensed *Alien vs. Predator*
arcade game (Alien Warrior + Predator Warrior sheets, via The Spriters
Resource), extracted by `tools/extract_frames.py` — see that script for
the exact source sheets and frame boxes. These sprites are for personal
use only; don't redistribute the app with them.

To reskin, drop your own right-facing RGBA PNGs into `assets/` with the
same filenames and set `Sprites.MapScale` to your pixels-per-unit.
`tools/avp_paint.py` (procedural shaded renders) and `tools/avp_art.py`
(pixel art) are earlier generations of the art pipeline, kept for reference.

## Run

Requires the .NET 8 Desktop Runtime (framework-dependent build).

```
publish\AVP.exe
```

It lives in the system tray (AVP logo icon). Right-click for the menu:

- **Start pomodoro (25 min)** — also triggered by double-clicking the icon.
  When the work session ends, the 5-minute break fight starts automatically.
- **Start break fight now (5 min)** — skip straight to the fight.
- **Demo fight (1 min)** — quick preview of the whole choreography.
- **Auto-restart after break** — loop work/break cycles continuously.
- **Stop** / **Exit**

The tray tooltip shows the remaining work/break time. The fight winner is
random each break.

CLI: `AVP.exe --fight [seconds]` starts a fight immediately on launch.

## Build

From WSL (SDK with `EnableWindowsTargeting`) or Windows:

```
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

Self-contained zip for other Windows machines (no .NET needed):

```
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist
```

## macOS port (AVP.Mac)

`AVP.Mac/` is an Avalonia port sharing the same assets and fight logic:
menu-bar (tray) pomodoro, transparent click-through fight overlay above the
Dock, audio via the system `afplay`. Build + package both architectures:

```
tools/package_mac.sh    ->  AVP-mac-arm64.zip / AVP-mac-x64.zip
```

Each zip holds an `AVP.app`; unzip, then right-click -> Open the first time
(the bundle is unsigned). Differences from Windows: the break-end music
fade is a simple stop (afplay has no live volume control), and the bundle
is untested on real hardware — built cross-platform from WSL.
