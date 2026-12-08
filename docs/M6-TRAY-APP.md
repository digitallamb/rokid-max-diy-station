# M6 — Tray app

`RokidDiyStation.App` is the Windows shell for the DIY spatial-anchor
station.  It hosts an H.NotifyIcon (tray icon) and a small WPF
settings window, owns the lifetime of the M5 spatial-anchor pipeline,
and registers global hotkeys - the `Ctrl+Shift+Win+Alt+<key>`
combinations, with an automatic fallback key when another application
already owns the first choice.  (The M5 CLI's own keys are Space / R /
S / Q, because they only apply while its console window has focus.)

## Quick start

```powershell
# Build everything
dotnet build -c Release

# Run the tray app
src/RokidDiyStation.App/bin/Release/net8.0-windows10.0.26100.0/RokidDiyStation.exe
```

You'll see a tray icon in the system notification area.  Right-click
for the menu (Show settings, Open / Close the spatial display, Bring the
mouse back, Pin panel here, Forget the panel, Recenter view, Calibrate
the gyro, Reload the app, Quit) or left-click to bring up the settings
window.  The four anchor and calibration items name the key combination
that was actually bound - see *Global hotkeys* below.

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
write — temp file then `File.Replace`).  All 20 fields:

| Field | Default | Notes |
|---|---|---|
| `UdpHost` | `127.0.0.1` | FreePIE UDP target host |
| `UdpPort` | `5555` | FreePIE UDP target port |
| `MaxPacketsPerSecond` | `250` | Rate cap (Core emitter) |
| `Smoothing` | `0.0` | 0..0.9 EMA alpha for orientation+position |
| `FovDegrees` | `60` | Output FOV hint (consumers may ignore) |
| `Autostart` | `false` | Write HKCU\…\Run value on save |
| `StartMinimised` | `false` | Start hidden in the tray on launch |
| `WorldLockMode` | `Strict` | `Strict` or `ComfortCone` |
| `ComfortConeDegrees` | `15` | Clamped to the widest cone the display can show |
| `ComfortConeRatePerSecond` | `3` | How fast the panel glides back to the gaze |
| `NeckModelScale` | `0.3` | Neck pivot; 0 is head-centred |
| `PanelDistanceMetres` | `2.0` | Distance the panel is pinned at |
| `PanelFovFraction` | `0.5` | Panel size as a fraction of the field of view |
| `PanelScalePercent` | `50` | The same size as the slider shows it |
| `CursorScale` | `1` | 3D cursor size multiplier |
| `AnchorHotkey` | `Ctrl+Shift+Win+Alt+Space` | Stored only — see below |
| `ResetHotkey` | `Ctrl+Shift+Win+Alt+R` | Stored only |
| `RecenterHotkey` | `Ctrl+Shift+Win+Alt+C` | Stored only |
| `DoubleTapRecenter` | `true` | The double-tap gesture is live |
| `AxisRemap` | `XYZ` | Permutation; future use |

There is no magnetometer setting: indoors the Max's metal chassis
dominates the field (measured ~108 µT against Earth's 25-65 µT) and the
correction swung with the device's orientation, so it damaged yaw and
left pitch and roll alone.  The filter runs without it.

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

The window has 7 sections (top to bottom):

1. **Status** — large state label, detailed line (Hz, position, Euler)
   updated 5×/s while streaming, the panel line, and the Set Anchor /
   Reset / Recenter / Calibrate buttons.
2. **Spatial panel (Rokid Max)** — the virtual display's live state and
   its Open / close button, the world-lock mode, the comfort cone, the
   cursor size and the panel size.
3. **Output (FreePIE UDP)** — host, port, max Hz, smoothing sliders.
4. **Tracking** — emit-head-position, **double-tap the glasses to
   recenter**, FOV, panel distance and neck-model sliders.
5. **Hotkeys** — read-only labels, filled from the bindings that
   registered (a fallback shows the key that was actually bound).
6. **System** — autostart, start-minimised, "Save settings" button.
7. **Status log** — ring buffer of 200 lines with timestamps.

Closing the window hides it (the tray app keeps running).  Use
**Quit** in the context menu to actually exit.

## Tests

361 pass (`dotnet test -c Release`): 219 in Core, 142 in App.

App tests cover:

- `AppSettings` defaults and `with` immutability
- `SettingsService` round-trip, missing file, corrupt file, atomic save
- `AxisRemap` parsing and round-trip
- `OrientationSmoother` alpha=0 (raw) and seeded state
- hotkey labels built from the registered binding - the F1 fallback,
  the `(not registered)` case, and every candidate keeping all four
  modifiers
- reload, the startup preflight, the virtual display's lifecycle, and
  the cursor scale

Core tests cover the tap detector (a double tap reported once as two,
head turns and shocks rejected, telemetry), the anchor actions
(recentring rebases the origin **and** re-pins the panel), and gyro
calibration (`BeginCalibration` keeps the origin and the panel).
