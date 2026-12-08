# M6 — Tray app

`RokidDiyStation.App` is the Windows shell for the DIY spatial-anchor
station.  It hosts an H.NotifyIcon (tray icon) and a small WPF
settings window, owns the lifetime of the M5 spatial-anchor pipeline,
and registers the same global hotkeys as the M5 CLI - the
`Ctrl+Shift+Win+Alt+<key>` combinations, with an automatic fallback
key when another application already owns the first choice.

## Quick start

```powershell
# Build everything
dotnet build -c Release

# Run the tray app
src/RokidDiyStation.App/bin/Release/net8.0-windows10.0.19041.0/RokidDiyStation.exe
```

You'll see a tray icon in the system notification area.  Right-click
for the menu (Open settings, Set anchor, Reset, Quit) or left-click
to bring up the settings window.

## CLI flags

The exe also takes a few shell-friendly flags for scripting:

| Flag | Effect |
|---|---|
| (no flag) | Start the tray app.  Honours `StartMinimised` from settings. |
| `--minimised` | Start minimised to the tray (overrides the saved setting). |
| `--discover` | List attached Rokid devices and exit.  Useful for smoke tests. |
| `--reset` | Delete `%APPDATA%\RokidDiyStation\settings.json` and exit. |

## Single instance

A named `Mutex` (`Local\RokidDiyStation.SingleInstance`) ensures only
one tray app is running at a time.  A second invocation sends a
"show" message to the first over a named pipe and exits 0.

## Settings

Persisted to `%APPDATA%\RokidDiyStation\settings.json` (atomic
write — temp file then `File.Replace`).  All 12 fields:

| Field | Default | Notes |
|---|---|---|
| `UdpHost` | `127.0.0.1` | FreePIE UDP target host |
| `UdpPort` | `5555` | FreePIE UDP target port |
| `MaxPacketsPerSecond` | `250` | Rate cap (Core emitter) |
| `UseMagnetometer` | `true` | M5 spatial-anchor mag correction |
| `Smoothing` | `0.0` | 0..0.9 EMA alpha for orientation+position |
| `FovDegrees` | `60` | Output FOV hint (consumers may ignore) |
| `Autostart` | `false` | Write HKCU\…\Run value on save |
| `StartMinimised` | `true` | Start hidden in tray on launch |
| `AnchorHotkey` | `Ctrl+Shift+Win+Alt+Space` | Stored only — see below |
| `ResetHotkey` | `Ctrl+Shift+Win+Alt+R` | Stored only |
| `RecenterHotkey` | `Ctrl+Shift+Win+Alt+C` | Stored only |
| `AxisRemap` | `XYZ` | Permutation; future use |

These three fields are carried for compatibility and nothing reads
them — changing them in the settings file has no effect.  The tray
menu and the settings window name the combination that
`RegisterHotKey` actually accepted, never a string kept beside the
request: the text is built from the `HotkeyBinding` itself (see
`HotkeyText`), so a fallback key is what the user sees.

## Global hotkeys

Registered via P/Invoke on a hidden WPF message-only window after
the settings window loads.  Each action offers a list of candidates;
the first one that `RegisterHotKey` accepts is the one that is bound:

| Action | First choice | Fallbacks |
|---|---|---|
| Pin panel here | `Ctrl+Shift+Win+Alt+Space` | `…F1`, `…F2` |
| Forget the panel | `Ctrl+Shift+Win+Alt+R` | `…F3` |
| Recenter view | `Ctrl+Shift+Win+Alt+C` | `…F4` |
| Calibrate the gyro | `Ctrl+Shift+Win+Alt+K` | `…F7` |
| Show/hide settings | `Ctrl+Shift+Win+Alt+H` | `…F5`, `…S` |
| Bring the mouse back | `Ctrl+Shift+Win+Alt+P` | `…G`, `…F6` |

`…` is `Ctrl+Shift+Win+Alt+`.  The fallback list exists because a
combination can belong to another application or to Windows itself —
measured on the machine this was developed on,
`Ctrl+Shift+Win+Alt+Space` was already taken, so *pin panel here*
was bound to `Ctrl+Shift+Win+Alt+F1`.

A fallback is not silent.  Registration logs
`Hotkey <combination> bound to "<action>".`, and the tray menu and
the settings window are built from the same `HotkeyBinding`
(`HotkeyText.MenuHeader` / `HotkeyLabels`), so they name the
combination that is actually held.  If every candidate is owned, the
item says `(not registered)` instead of claiming a key the app does
not hold, and the log records the failure.

## Autostart

On save with `Autostart = true` we write:

```
HKCU\Software\Microsoft\Windows\CurrentVersion\Run
   "RokidDiyStation" = "\"C:\path\to\RokidDiyStation.exe\" --minimised"
```

Verified end-to-end:

```
Autostart before: off
After enable: on  (expected: on)
After disable: off  (expected: off)
OK
```

## Architecture

```
+----------------- WPF (UI thread) -----------------+
|  TaskbarIcon (H.NotifyIcon.Wpf)                   |
|  MainWindow (settings + live status)              |
|  HotkeyBinding (Win32 RegisterHotKey)             |
+----------------- | ------------------------------+
                  | StatusChanged event (5 Hz)
+----------------- v ------------------------------+
|  TrackingService (background thread)              |
|    SpatialAnchor  (Core)                          |
|    OrientationSmoother                            |
|    FreePieEmitter (Core, UDP)                     |
|    HidSharpEnumerator (Core)                      |
+---------------------------------------------------+
```

`TrackingService.Start()` runs the pipeline on its own thread so the
WPF dispatcher stays responsive.  Status changes are marshalled back
to the UI via the `StatusChanged` event (the receiver is responsible
for `Dispatcher.Invoke` if it touches controls — `MainWindow` does).

## Settings UI

The window has 6 sections (top to bottom):

1. **Status** — large state label, detailed line (Hz, position,
   Euler) updated 5×/s while streaming.
2. **Output (FreePIE UDP)** — host, port, max Hz, smoothing sliders.
3. **Tracking** — magnetometer checkbox, emit-raw-position checkbox,
   FOV slider.
4. **Hotkeys** — read-only labels, filled from the bindings that
   registered (a fallback shows the key that was actually bound).
5. **System** — autostart, start-minimised, "Save settings" button.
6. **Status log** — ring buffer of 200 lines with timestamps.

Closing the window hides it (the tray app keeps running).  Use
**Quit** in the context menu to actually exit.

## Tests

69/69 pass (52 Core + 17 App).  App tests cover:

- `AppSettings` defaults and `with` immutability
- `SettingsService` round-trip, missing file, corrupt file, atomic save
- `AxisRemap` parsing and round-trip
- `OrientationSmoother` alpha=0 (raw) and seeded state
