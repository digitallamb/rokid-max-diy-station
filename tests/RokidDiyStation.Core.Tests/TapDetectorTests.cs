// SPDX-License-Identifier: MIT
//
// Tests for the tap detector ported from the macOS build.
//
// The detector is the one place in the app where a FALSE POSITIVE is
// expensive: a tap recentres the view, so a detector that fires on a
// head turn would move the panel whenever the user looked around.  So
// these tests spend most of their effort on the two gates - the gyro
// DERIVATIVE (fast turns are not taps) and the linear SHOCK (shakes
// are not taps) - and only then on counting.
//
// The waveform below is shaped after what the original notes describe:
// a tap is a spike in rotation rate, a return to rest, and then a
// smaller rebound as the frame rings.  The count happens on the
// rebound, so a model with no rebound would only ever count taps
// against their NEIGHBOUR - see
// A_Spike_Without_A_Rebound_Does_Not_Count_As_A_Tap.

using System.Globalization;
using System.Numerics;
using RokidDiyStation.Core.Input;
using Xunit;

namespace RokidDiyStation.Core.Tests;

public class TapDetectorTests
{
    /// <summary>One frame at the real stream's 437 Hz.</summary>
    private const ulong FrameNs = 2_287_000UL;

    private const float RestAccel = 9.81f;

    /// <summary>Run a whole simulated stream and collect the counts.</summary>
    private static List<int> Run(IEnumerable<(float GyroDeg, float Accel)> stream)
    {
        var detector = new TapDetector();
        var results = new List<int>();
        var ts = 1_000_000_000UL;
        foreach (var (gyroDeg, accel) in stream)
        {
            var gyro = new Vector3(gyroDeg * (MathF.PI / 180f), 0f, 0f);
            var taps = detector.Update(gyro, new Vector3(0f, accel, 0f), ts);
            if (taps > 0) results.Add(taps);
            ts += FrameNs;
        }
        return results;
    }

    /// <summary>Feed a whole stream into one detector, stamping it at 437 Hz.</summary>
    private static void Feed(TapDetector detector, IEnumerable<(float GyroDeg, float Accel)> stream)
    {
        var ts = 1_000_000_000UL;
        foreach (var (gyroDeg, accel) in stream)
        {
            var gyro = new Vector3(gyroDeg * (MathF.PI / 180f), 0f, 0f);
            detector.Update(gyro, new Vector3(0f, accel, 0f), ts);
            ts += FrameNs;
        }
    }

    /// <summary>The peak derivative in one telemetry line.</summary>
    private static float Peak(string line) =>
        float.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);

    private static void AddQuiet(List<(float, float)> stream, int frames, float gyroDeg = 0f)
    {
        for (var i = 0; i < frames; i++) stream.Add((gyroDeg, RestAccel));
    }

    /// <summary>
    /// One tap: a spike, the return to rest, and the frame's rebound.
    /// </summary>
    private static void AddTap(List<(float, float)> stream)
    {
        for (var i = 0; i < 3; i++) stream.Add((300f, 18f));   // spike (a real shock)
        AddQuiet(stream, 4);                                   // return to rest
        for (var i = 0; i < 2; i++) stream.Add((120f, RestAccel)); // rebound
        AddQuiet(stream, 3);
    }

    [Fact]
    public void A_Still_Stream_Reports_No_Taps()
    {
        var stream = new List<(float, float)>();
        AddQuiet(stream, 500);

        Assert.Empty(Run(stream));
    }

    [Fact]
    public void A_Double_Tap_Is_Reported_Once_As_Two()
    {
        var stream = new List<(float, float)>();
        AddQuiet(stream, 10);
        AddTap(stream);
        AddQuiet(stream, 20);   // a human gap: the second tap follows quickly
        AddTap(stream);
        AddQuiet(stream, 400);  // past the 750 ms sequence window

        // Exactly one report, and it is 2 - not a 1 followed by a 1.
        Assert.Equal(new[] { 2 }, Run(stream));
    }

    [Fact]
    public void A_Single_Tap_Is_Reported_As_One()
    {
        var stream = new List<(float, float)>();
        AddQuiet(stream, 10);
        AddTap(stream);
        AddQuiet(stream, 400);

        Assert.Equal(new[] { 1 }, Run(stream));
    }

    [Fact]
    public void A_Head_Turn_Is_Not_A_Tap_Even_When_It_Changes_Fast()
    {
        // The gyro derivative crosses the threshold repeatedly, which is
        // what a wiggly head movement looks like, but the glasses never
        // experience a linear shock.  The accel gate is the only thing
        // standing between this and a recentre on every glance.
        var stream = new List<(float, float)>();
        AddQuiet(stream, 10);
        for (var i = 0; i < 60; i++)
        {
            AddQuiet(stream, 6, gyroDeg: 0f);
            AddQuiet(stream, 6, gyroDeg: 300f);
        }
        AddQuiet(stream, 400);

        Assert.Empty(Run(stream));
    }

    [Fact]
    public void A_Shock_Without_Any_Rotation_Is_Not_A_Tap()
    {
        // Setting the glasses down, or a knock on the desk: plenty of
        // linear shock, no rotation spike at all.
        var stream = new List<(float, float)>();
        AddQuiet(stream, 10);
        for (var i = 0; i < 20; i++)
        {
            for (var j = 0; j < 4; j++) stream.Add((0f, 18f));
            AddQuiet(stream, 8);
        }
        AddQuiet(stream, 400);

        Assert.Empty(Run(stream));
    }

    [Fact]
    public void Telemetry_Shows_A_Missed_Tap_As_A_Peak_Under_The_Threshold()
    {
        // The whole point of the telemetry: a tap-shaped gesture whose
        // rotation spike is too soft still leaves a record.  The linear
        // shock gate is satisfied, so the peak naming a value below the
        // 2500 threshold says the gyro gate - not the accel gate - is
        // what rejected it.
        var detector = new TapDetector();
        var lines = new List<string>();
        detector.DebugLog = lines.Add;

        var stream = new List<(float, float)>();
        AddQuiet(stream, 10);
        for (var i = 0; i < 6; i++) stream.Add((8f, 18f));   // soft spike, real shock
        AddQuiet(stream, 450);

        Feed(detector, stream);

        Assert.Single(lines);
        Assert.Contains("threshold 2500", lines[0]);
        Assert.Contains("gate 3", lines[0]);
        Assert.InRange(Peak(lines[0]), 1f, 2499f);
    }

    [Fact]
    public void Telemetry_Reports_Once_A_Second_And_Resets_The_Peak()
    {
        // A real tap clears the threshold in the first second; the second
        // second is still, so its peak is zero.  That is what makes the
        // line a per-second measurement rather than a running maximum.
        var detector = new TapDetector();
        var lines = new List<string>();
        detector.DebugLog = lines.Add;

        var stream = new List<(float, float)>();
        AddQuiet(stream, 10);
        AddTap(stream);
        AddQuiet(stream, 900);

        Feed(detector, stream);

        Assert.True(lines.Count >= 2, string.Join(" | ", lines));
        Assert.True(Peak(lines[0]) >= 2500f, lines[0]);
        Assert.Equal(0f, Peak(lines[1]));
        Assert.Contains("taps 0", lines[1]);
    }

    [Fact]
    public void A_Spike_Without_A_Rebound_Does_Not_Count_As_A_Tap()
    {
        // The state machine counts a tap on its rebound, so a lone
        // rotation spike is a half-tap and is never reported.  This is
        // the shape the original thresholds were tuned for; asserting it
        // keeps a future "simplification" of the state machine honest.
        var stream = new List<(float, float)>();
        AddQuiet(stream, 10);
        for (var i = 0; i < 3; i++) stream.Add((300f, 18f));
        AddQuiet(stream, 400);

        Assert.Empty(Run(stream));
    }
}
