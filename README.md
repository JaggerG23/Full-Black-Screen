# Full Black Screen

A lightweight, zero-dependency, portable Windows 11 utility that makes selected monitors a full black screen on a schedule.

## Why This Exists

<b>[This entire README as well as the codebase was written using Gemini 4 Neon. I got tired of using questionable ad-filled websites to black out my screens at night so I prompted Gemini to make this. The obvious question is "Why don't you turn off your computer/monitors instead?", to which I respond with, I believe turning them on and off daily will only shorten the components lifespan. I currently have 5 external monitors that I power 24/7 for 5+ years (except for cleaning) and none of them have ever exhibited questionable behavior, thus I will continue to do so until I'm proven wrong and silly.]</b>

If you keep computers powered on overnight in a bedroom (for downloads, servers, background work, or remote access), monitor glow can make it hard to sleep—and powering monitors off manually or changing Windows display/power settings every night and morning gets tedious fast.

**Full Black Screen** solves this simply:

- Pick the specific monitors you want to blank (or blank all of them).
- Set a nightly trigger time and a morning disable time (for example, `11:00 PM` → `7:00 AM`).
- Your chosen screens turn pitch black automatically at bedtime while your PC keeps running untouched, then restore themselves automatically in the morning so you can sit down and keep using your computers.

## Why It's Lightweight

- **Tiny single executable (~50 KB)**: Compiles straight into a standalone native Win32/WinForms `.exe` using Windows 11's built-in `.NET Framework 4.x` compiler (`csc.exe`)—no Electron, no heavy frameworks, no runtime installers, and no external NuGet packages.
- **Zero background bloat**: No Windows services, no telemetry, and no updater daemons. While idle in the tray, it only runs a lightweight 1-second schedule check and pure `#000000` topmost windows when active, using negligible CPU and memory.
- **Truly portable**: Copy `MonitorBlackout.exe` onto any Windows 11 PC (or a USB drive) and run it directly. All settings are stored in a plain-text `MonitorBlackout.ini` right next to the executable—nothing hidden in `%AppData%`.

## Features

- **Zero external dependencies**: Compiles directly with Windows 11's built-in .NET Framework 4.x `csc.exe` compiler—no Visual Studio, NuGet, or runtime installer required.
- **Selective multi-monitor blackout**: Blank all displays or pick specific monitors using hardware-stable IDs. Includes an **Identify** button to flash numbered badges on each screen.
- **Mixed-DPI & taskbar safe**: Per-Monitor V2 DPI-aware overlays positioned via Win32 `SetWindowPos` and `WM_DPICHANGED` handling so scaling differences never leave bright edges or exposed taskbars.
- **Overnight scheduling**: Supports both same-day and overnight windows (for example, `23:00` to `07:00`) with per-day checkboxes and smart manual override tracking.
- **Bedroom-friendly safeguards**: Optional hidden cursor (`1x1` transparent cursor), `Esc` / double-click dismissal, ignores accidental mouse bumps, and global `Ctrl+Alt+B` toggle.
- **Portable configuration**: All settings live in `MonitorBlackout.ini` right next to `MonitorBlackout.exe`.

## Quick Start

1. Double-click **`MonitorBlackout.bat`**.
2. On first run (or whenever `src\*.cs` changes), `MonitorBlackout.bat` compiles `MonitorBlackout.exe` automatically using Windows 11's built-in `csc.exe` and launches the app without keeping a console window open.
3. Choose the monitors you want to blank, optionally configure your schedule, and click **Black Out Now** (or press **`Ctrl+Alt+B`**).

To force a clean verbose rebuild at any time, run **`Build.bat`**.

## Portable Multi-PC Deployment

Once built, **`MonitorBlackout.exe`** is completely standalone:

- Copy `MonitorBlackout.exe` to any USB drive or folder on another Windows 10/11 PC—no `.bat` or `src\` folder is needed on target machines.
- Optionally copy `MonitorBlackout.ini` alongside `MonitorBlackout.exe` to carry over your schedule and behavior preferences (monitor selections automatically match by hardware monitor ID when present).

## Overnight Scheduling & Manual Overrides

- An overnight range such as **11:00 PM → 07:00 AM** is attributed to the day the blackout starts (e.g., enabling **Fri** blacks out from Friday 11:00 PM until Saturday 7:00 AM).
- **Waking up early**: If you manually restore screens (or press `Esc` / `Ctrl+Alt+B`) at 6:15 AM, screens stay on without re-triggering, and the schedule automatically re-arms for the next transition (11:00 PM).
- **Turning on early**: Manually blacking out at 10:00 PM stays dark through the 11:00 PM start and restores automatically at 7:00 AM.

## Hotkeys, Tray & CLI Flags

- **`Ctrl+Alt+B`**: Global hotkey to toggle blackout on/off (can be disabled in Behavior settings).
- **`Esc` or Double-Click** on a blacked-out monitor: Restores screens when *Allow Esc or double-click to exit blackout* is enabled.
- **System Tray**: Closing the window minimizes to the system tray. Right-click the tray icon to toggle blackout, enable/disable the schedule, or exit completely.
- **CLI flags**:
  - `MonitorBlackout.exe --minimized` — starts hidden in the system tray (used automatically when *Launch automatically at Windows startup* + *Start minimized to system tray* are enabled).
  - `MonitorBlackout.exe --blackout` — starts with blackout immediately activated.

## Windows SmartScreen Note

Because `MonitorBlackout.exe` is self-compiled without a paid code-signing certificate, copying the `.exe` from the internet or across machines may trigger a **Windows protected your PC** (SmartScreen) prompt.

- Click **More info** → **Run anyway**, or simply compile locally on that PC by running `Build.bat` or `MonitorBlackout.bat`.
