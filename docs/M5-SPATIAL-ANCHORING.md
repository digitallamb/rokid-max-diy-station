# M5 — Spatial anchoring

`RokidDiyStation.Core.Fusion.SpatialAnchor` lets the DIY station hold
a virtual coordinate system in space using only the Rokid Max's
9-DoF IMU — no SLAM, no inside-out cameras, no Rokid Station
required.

The intended use case is "pin a window" or "pin a 3D widget" in
the user's view (think Apple Vision Pro pinned window, or Quest 3
pinned browser tab).  When the user turns their head, the window
stays where it was in the world; when the user walks forward, the
window stays at the same physical location.

## Why this is hard with a 9-DoF IMU only

A consumer-grade accel has ~0.1 m/s² of bias.  Double-integrated
over 10 s, that's ~5 m of position drift.  We attack the problem
in three layers:

1. **Mag correction (M5.1)**: keeps the absolute heading stable.
   Without this the orientation drifts in yaw within minutes and
   any "pinned" object slowly rotates out of view.
2. **Gyro bias subtraction (M5.2)**: averages the gyro offset over
   the stationary samples at startup - the first 200 are a straight
   average, after which a 2 s exponential moving average keeps
   following the thermal drift - and subtracts the current estimate
   from every subsequent sample, so the orientation does not drift
   from the bias.
3. **Zero-velocity updates (M5.3 + M5.4)**: a stationary detector
   fires when `|gyro| < 0.04 rad/s` and `|accel| ≈ g` for 150 ms.
   While stationary, velocity is forced to zero and the position
   bleeds back toward the origin with a 60 %-per-sample decay.  This
   is the same ZUPT technique used by foot-mounted pedestrian INS.

The result is a position that stays within a few centimetres while
the user is moving slowly, and snaps back to the origin whenever
the user pauses.  For "pin a window" this is more than enough.

## Wire format (unchanged from M4)

The CLI still emits FreePIE-compatible 50-byte packets on UDP, but
with `flags = Raw | Orient` (0x03) so the receiver gets both:

```
offset  size  field
------  ----  -----
0       1     pad (always 0)
1       1     flags (0x03 = Raw + Orient)
2       4     rawX  (metres)   ← new in M5
6       4     rawY  (metres)   ← new in M5
10      4     rawZ  (metres)   ← new in M5
14..38  24    zero padding
38      4     yaw   (radians)
42      4     pitch (radians)
46      4     roll  (radians)
```

The `rawX/Y/Z` are the head's position in the **anchor frame** —
i.e. relative to wherever the user last pressed the
"set anchor here" hotkey.

## CLI

```powershell
# Live mode with hotkeys:
#   Space = set anchor here (rebases the world origin)
#   R     = reset (clears bias + position, restart calibration)
#   S     = print status
#   Q / Esc = quit
dotnet run --project src/RokidDiyStation.Cli -c Release -- fusion-emit `
    --host 127.0.0.1 --port 5555

# Replay mode (no hotkeys, exits after the file is consumed)
dotnet run --project src/RokidDiyStation.Cli -c Release -- fusion-emit `
    --replay docs/fixtures/raw-200.bin --port 5556 --no-hotkey

# Old M3/M4 behaviour (orientation only, no position, hotkeys off)
# not exposed — M5 always emits both.
```

## Calibration

On first start the filter is in state `Calibrating`:

1. Hold the glasses still for about half a second.  The
   `StationaryDetector` has to accept the samples first - 150 ms of
   quiet - and then the `GyroBiasEstimator` folds every stationary
   sample in.  The first 200 stationary samples are a straight
   average, so one noisy reading cannot define the estimate; once
   that is reached the estimate becomes a 2 s exponential moving
   average and keeps following the gyro's thermal drift for the rest
   of the session.  It is deliberately not frozen: the bias moves as
   the frame warms up.
2. Press **Space** while looking at the spot where you want the
   virtual screen to be.  This rebases the world origin to your
   current pose, so `(pos = 0, 0, 0, q = identity)`.
3. Move around.  The position is relative to step 2.

If the orientation drifts noticeably during a long session
(magnetometer indoors is unreliable in some rooms), press
**R** to restart calibration, then **Space** again to re-anchor.

### Re-calibrating mid-session

Bias is not a one-off: the glasses warm up, and MEMS zero-rate offset
moves with temperature. `SpatialAnchor.BeginCalibration()` discards the
current estimate and learns it again, which is what the app's
**Calibrate the gyro** action calls (`Ctrl+Shift+Win+Alt+K`, the settings
button, or the tray menu; ported from the macOS build, where one of
these took measured drift from about 3.3 °/min to 0.14 °/min).

The glasses have to be put down and left still: only samples the
stationary detector accepts are folded into the estimate, so a worn head
defers completion rather than producing a bad bias. Unlike `Reset()`,
this keeps the world origin, the position and the pinned panel, so
nothing jumps when it starts; when the estimate is trustworthy again
the view is recentred.

### Double-tap to recenter

Two quick taps on the frame do what the recenter hotkey does, with no
keyboard involved.  `TapDetector` counts the gesture from the gyro
stream; `TrackingService` acts on a count of exactly 2 and calls
`Recenter()`, which is two things in order:

1. `SpatialAnchor.SetAnchorHere()` - the world origin moves to the
   current pose, so the head reads `(0, 0, 0)` and identity again;
2. `SpatialAnchorService.AnchorHere()` - the panel is re-pinned at the
   new gaze.

Both halves are needed.  The panel's pose is stored in the anchor
frame, so rebasing the origin without re-pinning would leave the panel
a frame stale - a visible lurch rather than a recentre.  The gesture is
the setting **Double-tap the glasses to recenter** (`DoubleTapRecenter`,
on by default, Settings → Tracking).  The detector is fed even when the
gesture is off, so the `[tap]` telemetry still reports what the IMU saw
while the thresholds are tuned.

### Reading the diagnostic log

Both features report themselves in
`%LOCALAPPDATA%\RokidDiyStation\diag.log`, so a gesture or a
calibration can be judged without a debugger:

```
[tap] gyroDeriv 62 (threshold 2500) accelJump 0.0 (gate 3.0) state Idle taps 0
CAL 1s: samples=93/200 stationary=True bias=(0.001,0.005,-0.001) °/s
```

The `[tap]` line is printed once a second by the detector itself: the
peak gyro derivative and the largest change in acceleration since the
previous report, against both gates, plus how far the state machine
got.  That is how a gesture that does NOT register is told apart from
one that never happened — a tap should push `gyroDeriv` past 2500 with
`accelJump` above 3, and a missed tap shows the peak it actually
reached instead of silence.  For scale: glasses resting on a desk
measured 60-80 °/s² in one session, so a real tap has to be roughly
thirty times the room's own noise.  `taps 1` after a double tap means
the second tap was swallowed, so the panel correctly did not move.

`CAL 1s` appears only while a user-requested calibration is running.
Only stationary samples are folded into the bias, so a count that stops
moving means the glasses are still being handled; when the estimate is
trustworthy the log switches to `Calibrated — gyro bias x, y, z °/s`
and the view is recentred.

A recenter - from the hotkey, the tray menu, or a double tap - logs both
of its halves together:

```
Re-anchor: origin euler (-176.5,24.6,-163.7)° -> (0.0,-0.0,0.0)°; panel dir (0.26,0.42,0.87) -> (0.00,0.00,-1.00); off-gaze 0.0° -> 0.0°
```

The two direction vectors are measured in *different* frames (the old
one before the rebase, the new one after it), so they are not directly
comparable; the panel-to-gaze angle is frame-invariant, which is why it
is reported.  It is 0 on both sides when the panel was already on the
gaze - pinning puts it there - and nonzero before only if the head
turned away from the panel since it was pinned.

## Hand-verified end-to-end

```
$ dotnet run --project src/RokidDiyStation.Cli -c Release --no-build -- fusion-emit `
    --replay docs/fixtures/raw-200.bin --port 5557 --no-hotkey --timeout 1
Packets: 200  flags=0x3  last pos=(0,0,0)  eul=y=-0.06° p=6.98° r=0.65°
```

200/200 packets received on a localhost UDP receiver.  Flags=0x3
confirms both raw position and orientation are shipped.  The final
position is (0,0,0) because the capture is stationary — ZUPT keeps
it pinned.  The final Euler matches what the M3 analyzer prints
on the same fixture.

## Limitations

* **Drift while moving**: position drift grows with motion
  intensity.  After 30 s of walking the absolute position can be
  off by 0.3-1 m.  The drift is reset every time the user pauses.
* **No absolute heading indoors**: magnetometer is sensitive to
  metal in walls/furniture.  Outdoors it works; indoors you'll
  see the orientation slowly twist.
* **No scale or gravity calibration**: we trust the IMU's stated
  accel scale and the standard 9.80665 m/s² gravity.  If the IMU
  is mis-calibrated, the world origin will appear to slowly drift
  even when stationary (ZUPT eventually corrects it).
* **M5 is a "best effort" solution**.  Real spatial anchoring needs
  cameras or ultra-wideband; this is a credible workaround using
  the hardware the glasses already have.
