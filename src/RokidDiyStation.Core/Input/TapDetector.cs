// SPDX-License-Identifier: MIT
//
// Detects the wearer physically tapping the glasses, from the IMU stream.
//
// Ported from the macOS build (github.com/digitallamb/rokid-spatial,
// Sources/RokidKit/TapDetector.swift), which in turn took its state
// machine, thresholds and timings from XRLinuxDriver's multitap.c.
// Those numbers were tuned against real taps on this exact hardware,
// so they are carried over unchanged rather than re-derived here.
//
// WHY THIS IS NOT JUST A GYRO THRESHOLD
// -------------------------------------
// A finger tap on the frame shows up as a spike in rotation rate far
// sharper than any head movement.  Measured on the Rokid Max: still
// wear peaks near 700 deg/s2, vigorous head shakes near 1,800, real
// taps 4,300 and up.  So the detector watches the DERIVATIVE of the
// gyro magnitude over a very short window, not the magnitude itself -
// a slow turn can reach any magnitude, but it cannot change that fast.
//
// A second gate matters just as much: a tap is a linear shock as well
// as a rotation.  Head shakes measured a change of at most 1.5 m/s2
// between consecutive samples, taps at least 8.  Requiring both gates
// is what stops a violent head turn from reading as a tap.
//
// THE SHAPE IT IS LOOKING FOR
// ---------------------------
// One tap is a rise in the derivative, a fall back, and then the frame
// ringing in the other direction (the rebound).  The tap is COUNTED on
// the rebound, not on the initial spike - that is what the original
// state machine does, and a tap sequence is reported only once it has
// been quiet for MaxTapPeriodMs.  A double tap therefore arrives as a 2
// about three quarters of a second after the first tap, which is the
// pause the user needs to see the panel move without the second tap
// being swallowed.
using System.Numerics;

namespace RokidDiyStation.Core.Input;

/// <summary>
/// Tuning for <see cref="TapDetector"/>.
/// </summary>
/// <remarks>
/// The defaults are the values measured on Rokid Max hardware in the
/// macOS build.  They are exposed so a future tuning session can
/// experiment without editing the detector, not because an app should
/// change them: a threshold that is wrong for this hardware makes the
/// feature either dead or twitchy.
/// </remarks>
public sealed record TapDetectorOptions
{
    /// <summary>Gyro-derivative threshold, in degrees per second squared.</summary>
    public float GyroDerivativeThreshold { get; init; } = 2500f;

    /// <summary>Minimum linear shock between consecutive samples, in m/s².</summary>
    public float AccelDeltaGate { get; init; } = 3f;

    /// <summary>Derivative magnitude below which the frame counts as quiet again.</summary>
    public float PauseThreshold { get; init; } = 100f;

    /// <summary>Window between tap starts within which taps are one sequence, ms.</summary>
    public ulong MaxTapPeriodMs { get; init; } = 750;

    /// <summary>A real tap rises and falls within this many ms.</summary>
    public ulong MaxTapDurationMs { get; init; } = 70;

    /// <summary>Quiet time required between taps, ms.</summary>
    public ulong MinPauseMs { get; init; } = 10;

    /// <summary>
    /// Width of the derivative window, in seconds.
    /// </summary>
    /// <remarks>
    /// Deliberately much shorter than multitap.c's 25 ms.  A tap's gyro
    /// spike lasts only a few samples at 437 Hz, and a 25 ms window
    /// averaged it down to about 270 deg/s2 on the real hardware - seven
    /// times under the threshold - while slow head motion sat near 60.
    /// 5 ms keeps the spike's sharpness, which is the very thing that
    /// distinguishes a tap from a head turn.
    /// </remarks>
    public float WindowSeconds { get; init; } = 0.005f;

    /// <summary>Nominal IMU sample rate, Hz.  Only sizes the window.</summary>
    public float SampleRate { get; init; } = 437f;
}

/// <summary>
/// Counts taps on the glasses from the raw IMU stream.
/// </summary>
/// <remarks>
/// Feed every sample, in order, and read the return value: it is 0
/// while a tap sequence is in progress and the final count (1, 2, 3…)
/// when the sequence ends.  The detector keeps no clock of its own - it
/// uses the sample timestamps - so it behaves identically on real
/// hardware and in a replay, and its tests can step it deterministically.
/// </remarks>
public sealed class TapDetector
{
    private enum State
    {
        Idle,
        Rise,
        Fall,
        Pause,
    }

    private readonly TapDetectorOptions _options;
    private readonly float[] _window;
    private readonly int _windowSize;
    private int _writeIndex;
    private bool _filled;

    private State _state = State.Idle;
    private ulong _tapStartMs;
    private ulong _pauseStartMs;
    private int _tapCount;
    private float? _previousAccelMagnitude;

    private float _telemetryPeak;
    private float _telemetryAccelPeak;
    private ulong? _telemetryLastLogMs;

    /// <summary>
    /// Diagnostic tap telemetry, called at most once a second: the peak
    /// gyro derivative and accel jump seen since the last call, against
    /// the thresholds, plus the current state and tap count.
    /// </summary>
    /// <remarks>
    /// Ported from the macOS build, where this is how the thresholds
    /// were measured.  It exists because a tap that does NOT register
    /// is otherwise indistinguishable from a tap that never happened:
    /// without the peak there is nothing in the log but silence.  A
    /// gesture the detector misses shows up here as a peak under
    /// <see cref="TapDetectorOptions.GyroDerivativeThreshold"/> (or an
    /// accel jump under <see cref="TapDetectorOptions.AccelDeltaGate"/>),
    /// which says which of the two gates rejected it.
    /// </remarks>
    public Action<string>? DebugLog { get; set; }

    public TapDetector(TapDetectorOptions? options = null)
    {
        _options = options ?? new TapDetectorOptions();
        // Truncated, like the original: at 437 Hz a 5 ms window is two
        // samples, and the derivative is then the change across those
        // two samples, scaled to per-second by the same factor.
        _windowSize = Math.Max(2, (int)(_options.WindowSeconds * _options.SampleRate));
        _window = new float[_windowSize];
    }

    /// <summary>
    /// Feed one IMU sample.  Returns the completed tap count when a tap
    /// sequence ends, else 0.
    /// </summary>
    /// <param name="gyro">Angular rate, rad/s, device frame.</param>
    /// <param name="accel">Acceleration, m/s², device frame.</param>
    /// <param name="timestampNs">Sample timestamp, nanoseconds.</param>
    public int Update(Vector3 gyro, Vector3 accel, ulong timestampNs)
    {
        var timestampMs = timestampNs / 1_000_000UL;
        var magnitude = gyro.Length() * (180f / MathF.PI);  // deg/s

        // The second gate: a tap is first and foremost a linear shock.
        // The change in accel magnitude between consecutive samples is
        // what separates a tap from a head turn that happens to be fast.
        var accelMagnitude = accel.Length();
        var accelDelta = _previousAccelMagnitude is { } previous
            ? MathF.Abs(accelMagnitude - previous)
            : 0f;
        _previousAccelMagnitude = accelMagnitude;
        if (DebugLog is not null) _telemetryAccelPeak = MathF.Max(_telemetryAccelPeak, accelDelta);

        var oldest = _window[_writeIndex];
        _window[_writeIndex] = magnitude;
        _writeIndex = (_writeIndex + 1) % _windowSize;
        if (_writeIndex == 0) _filled = true;
        if (!_filled) return 0;

        // Rate of change across the window, extrapolated to per-second
        // so the thresholds do not depend on the window's length.
        var acceleration = (magnitude - oldest) * _options.SampleRate / _windowSize;

        if (DebugLog is { } log)
        {
            _telemetryPeak = MathF.Max(_telemetryPeak, acceleration);
            if (_telemetryLastLogMs is not { } last)
            {
                // Start the one-second window at the first real sample,
                // so the first report covers a full second rather than
                // whatever fraction is left of the clock's first tick.
                _telemetryLastLogMs = timestampMs;
            }
            else if (unchecked(timestampMs - last) > 1000)
            {
                log($"gyroDeriv {_telemetryPeak:F0} " +
                    $"(threshold {_options.GyroDerivativeThreshold:F0}) " +
                    $"accelJump {_telemetryAccelPeak:F1} " +
                    $"(gate {_options.AccelDeltaGate:F1}) " +
                    $"state {_state} taps {_tapCount}");
                _telemetryPeak = 0;
                _telemetryAccelPeak = 0;
                _telemetryLastLogMs = timestampMs;
            }
        }

        // A sequence ends when no new tap has started within the
        // period.  This is the ONLY place a count is reported, which is
        // what makes a double tap a single 2 rather than a 1 followed
        // by another 1.
        var tapElapsed = unchecked(timestampMs - _tapStartMs);
        if ((_tapCount > 0 || _state != State.Idle) && tapElapsed > _options.MaxTapPeriodMs)
        {
            _state = State.Idle;
            var completed = _tapCount;
            _tapCount = 0;
            return completed;
        }

        switch (_state)
        {
            case State.Idle:
                if (acceleration > _options.GyroDerivativeThreshold
                    && accelDelta > _options.AccelDeltaGate)
                {
                    _tapStartMs = timestampMs;
                    _state = State.Rise;
                }
                break;

            case State.Rise:
                // The spike is over: now wait for the rebound.
                if (acceleration < 0) _state = State.Fall;
                break;

            case State.Fall:
                if (acceleration > 0)
                {
                    if (tapElapsed > _options.MaxTapDurationMs)
                    {
                        // Too slow to be a tap - it was a head movement.
                        _state = State.Idle;
                        _tapCount = 0;
                    }
                    else
                    {
                        _tapCount++;
                        _pauseStartMs = timestampMs;
                        _state = State.Pause;
                    }
                }
                break;

            case State.Pause:
                // Wait for the frame to settle before looking for the
                // next tap, or one tap's ringing would be counted twice.
                if (MathF.Abs(acceleration) < _options.PauseThreshold)
                {
                    if (unchecked(timestampMs - _pauseStartMs) > _options.MinPauseMs)
                        _state = State.Idle;
                }
                else
                {
                    _pauseStartMs = timestampMs;
                }
                break;
        }

        return 0;
    }
}
