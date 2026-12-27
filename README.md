# Rust Vibrance

A small Windows utility that gives **Rust** a per-game color look â€” stronger colors and a night-time shadow boost â€” **without touching the game**. Vibrance goes through the NVIDIA driver and brightness through Windows' display gamma, so nothing is injected into Rust, hooked or modified.

![Display page](docs/display.png)

> **Why not ReShade or NVIDIA filters?** Rust blocks NVIDIA Freestyle filters, and injectors like ReShade risk Easy Anti-Cheat. Rust Vibrance stays outside the game: it only uses the same supported APIs that NVIDIA Control Panel and Windows' own color settings use.

## Features

- **Digital Vibrance boost** (NVIDIA): applied to the monitor Rust is on, only while Rust is running, so your desktop stays normal.
- **Night mode** (default hotkey **F9**): a shadow-lift curve tuned on a real Rust night scene. It stretches the near-black range where ground detail hides, keeps true black black, and doesn't blow out lit areas.
- **Gamma, brightness and contrast** controls, through the Windows gamma ramp.
- **Global hotkeys** you can record from the dashboard: master vibrance (F10), night mode (F9), restore defaults (unset). Conflicts are detected, and by default the keys are only grabbed while Rust is running.
- **Profiles**: built-in Default, Daytime and Night, a Custom slot that remembers your last unsaved edits, and your own saved profiles (save, rename, update, delete).
- **System tray**: closing the dashboard keeps effects running. The tray menu toggles effects, opens the dashboard or exits.
- **Safe restore**: original display settings come back on exit, when you turn an effect off, when Rust closes, and when Rust crashes or freezes. If the app itself is killed, it restores them the next time it starts.
- **Light on resources**: one cheap check every 1.5 s while Rust is closed, every 0.5 s while it runs. No overlay, no rendering hooks.
- Optional **start with Windows** (off by default).

| Hotkeys | Profiles | Settings |
|---|---|---|
| ![Hotkeys](docs/hotkeys.png) | ![Profiles](docs/profiles.png) | ![Settings](docs/settings.png) |

## Requirements

- Windows 10 or 11 (64-bit)
- An NVIDIA GPU with a current driver, for vibrance. Gamma, brightness, contrast and night mode work on any GPU.
- Nothing else. The app targets .NET Framework 4.8, which ships with Windows.

## Install

1. Download `RustVibrance.exe` from [Releases](../../releases), or build it yourself (below).
2. Put it anywhere, for example `C:\Tools\RustVibrance\`, and run it.
3. Start Rust. The status pills at the top turn green when effects are live.

Settings are stored in `%APPDATA%\RustVibrance\settings.json`.

## Usage

| Action | How |
|---|---|
| Night mode on/off | **F9** in game, the Night mode switch, or the tray menu |
| Vibrance on/off | **F10**, the Digital Vibrance switch, or the tray menu |
| Change a hotkey | Hotkeys â†’ **Record keybind**, then press a key or a Ctrl/Alt/Shift combination (Esc cancels) |
| Save a look | Profiles â†’ **Save current as newâ€¦** |
| Exit and restore everything | Tray icon â†’ **Exit**, or Settings â†’ **Exit Rust Vibrance** |

Vibrance uses the NVIDIA Control Panel scale: **50% = normal, 100% = maximum**. Night mode's shadow boost is a percentage of the tuned curve: 100% is the tuned value, and up to 130% brightens more but adds grey and banding. Windows refuses gamma ramps that are too extreme, so 130% is the cap. If a strong mix of night, gamma, brightness and contrast is still refused, the app applies the strongest version Windows accepts and says so on the dashboard.

### Command line

| Option | Purpose |
|---|---|
| `--tray` | Start minimized in the tray (used by start with Windows) |
| `--exit` | Ask the running instance to restore the display and quit |
| `--settings <dir>` | Use a different settings folder |
| `--target <name>` | Watch a different process for this session (default `RustClient`) |
| `--selftest <file>` | Run the built-in tests and write results to a file |
| `--snapshot <png> --page <name>` | Render a dashboard page to an image without showing it |

## Build

No SDK needed: the build uses the C# compiler that ships with Windows.

```bat
app\build.bat
```

The output is `bin\RustVibrance.exe`. To run the tests:

```bat
bin\RustVibrance.exe --selftest result.txt
```

## How it works

- **Vibrance**: `nvapi64.dll` through `nvapi_QueryInterface` (`NvAPI_Initialize`, `NvAPI_EnumNvidiaDisplayHandle`, `NvAPI_GetAssociatedNvidiaDisplayName`, `NvAPI_GetDVCInfo`, `NvAPI_SetDVCLevel`). The legacy DVC range starts at the Control Panel's 50%.
- **Brightness**: `SetDeviceGammaRamp` on the monitor Rust's window is on. Night mode, contrast, brightness and gamma combine into one ramp.
- **Game detection**: the `RustClient` process with a visible main window. A window Windows reports as hung (`IsHungAppWindow`) counts as closed, so a crashed game doesn't leave your desktop boosted.
- **Self-healing**: each tick reads the actual driver values and re-applies them if something reset them, such as a driver reset after a GPU crash or a fullscreen mode switch.
- **Crash safety**: original values are written to `restore.json` on start and deleted after a clean restore. If the file is still there at the next start, those originals are restored first.

## Limitations

- **Screenshots and recordings don't show the effect.** Vibrance and the gamma ramp are applied on the way to the monitor, after the frame is captured. That's inherent to the driver-level approach.
- **No separate saturation slider.** On NVIDIA, Digital Vibrance is the driver's saturation control, and the gamma ramp can't change saturation.
- **Windows caps how far the gamma ramp can go.** Every slider works alone at its extremes, but strong combinations get scaled back automatically (shown on the dashboard).
- **Windows Night Light / f.lux** also use the gamma ramp and will fight with night mode on Rust's monitor.
- If the game draws an area as pure black, no curve can recover detail there.
- Fullscreen-exclusive mode may ignore the gamma ramp. Borderless windowed works.

## Legacy script

`RustVibrance.ps1` (started by `RustVibrance.bat`) is the original PowerShell version: vibrance plus F9 night mode. The app replaces it, and the two refuse to run at the same time.

---

Not affiliated with Facepunch Studios or NVIDIA. Use at your own risk.

Licensed under the [MIT License](LICENSE).
