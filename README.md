# avp — Alien vs Predator pomodoro timer

A pomodoro timer that lives in the Windows system tray (and the macOS menu
bar). Work for 25 minutes; when the break starts, a pixel-art Alien stalks in
from the left of your screen, a Predator walks in from the right, and they
fight it out on top of your taskbar until the break is over.

![The fight](docs/fight.gif)

<img src="docs/panel.png" width="320" align="right" alt="The control panel">

**The timer**

- Click the tray icon for the panel: start, pause, skip, add 5 minutes, stop.
  Space starts or pauses, Esc closes.
- The tray icon itself shows the minutes left: green for work, orange for a
  break, gray when paused.
- Every 4th break is a long one (configurable, or off).
- Pauses while the screen is locked, and doesn't count time spent asleep.
- Keeps today's count, your streak, the last seven days, and the all-time
  Alien – Predator score.
- Stays out of the way: no fights over full-screen apps, games or
  presentations (configurable), and the overlay never takes clicks or focus.

**The fight**

- Best of 1, 3 or 5 rounds depending on the length of the break, with health
  bars, K.O.s and a clock that counts down your break. Long breaks get
  several bouts.
- The Alien claws, pounces, whips its tail and spits acid (which eats into
  your taskbar). The Predator has wrist blades, a spear, a smart disc, the
  plasma caster and a cloak.
- Four finishers, and the winner drags the loser off-screen — always just
  before the break ends.

<br clear="both">

## Run

Windows, with the .NET 8 Desktop Runtime:

```
publish\AVP.exe
```

Right-click the tray icon for the settings: session lengths, auto-restart,
fighter size, which screen to fight on, sound, music, notifications, start with
Windows.

| Command line | |
|---|---|
| `AVP.exe` | start and open the panel (or open the running copy's panel) |
| `AVP.exe --tray` | start quietly |
| `AVP.exe --fight [seconds]` | start a break right away |
| `AVP.exe --work <seconds>` | short work session, to watch the hand-over |

Settings, stats and the log are in `%LOCALAPPDATA%\AVP` (macOS:
`~/Library/Application Support/AVP`). Set `AVP_DATA` to use another folder,
for example while testing.

## Build

From Windows or WSL, with the .NET 8 SDK:

```
dotnet publish avp.csproj -c Release -r win-x64 --self-contained false -o publish
dotnet test AVP.Tests
```

Self-contained build for Windows machines without .NET:

```
dotnet publish avp.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist
```

macOS, both architectures (`AVP-mac-arm64.zip` and `AVP-mac-x64.zip`):

```
tools/package_mac.sh
```

The bundle is unsigned; the zip contains first-run instructions. The macOS
build has only been run on Linux, not on a real Mac. Compared to Windows it
has no full-screen detection, screen choice or start-at-login option, and the
music stops instead of fading.

## Layout

| | |
|---|---|
| `AVP.Core/` | everything shared: timer, stats, fight simulation, all drawing (SkiaSharp) |
| `Windows/` | the Windows app (`avp.csproj`): tray, layered windows, audio |
| `AVP.Mac/` | the macOS app (Avalonia) |
| `AVP.Tests/` | tests for the timer, the app logic and the fight |
| `tools/FightPreview/` | renders a fight to PNG frames without a window |
| `tools/*.py` | the art and sound pipelines |

Fight choreography is in `AVP.Core/Fight/FightScene.Script.cs`, written as
scripts that read top to bottom; adding a move is one method plus a line in
`Exchange()`.

## Art

The characters are RGBA PNGs in `assets/`: real frames from Capcom's licensed
*Alien vs. Predator* arcade game (via The Spriters Resource), extracted by
`tools/extract_frames.py` — see that script for the source sheets and frame
boxes. These sprites are for personal use only; don't redistribute the app
with them.

To reskin, drop your own right-facing PNGs into `assets/` with the same
filenames, at `SpriteSet.MapScale` (2) pixels per unit. `tools/avp_paint.py`
and `tools/avp_art.py` are earlier generations of the art, kept for reference.
