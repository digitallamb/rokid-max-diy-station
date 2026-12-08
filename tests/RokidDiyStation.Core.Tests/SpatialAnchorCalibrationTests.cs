// SPDX-License-Identifier: MIT
//
// Tests for the mid-session gyro calibration ported from the macOS
// build (rokid-spatial's "Calibrate" action).
//
// The action exists because gyro bias is the dominant source of drift:
// a 0.02 rad/s offset is 68 degrees a minute if it is integrated
// blindly.  The estimator learns the bias from stationary samples, so
// what has to be true is:
//
//   * starting a calibration discards the estimate and NOTHING else -
//     the world origin, the pose and the fusion's history survive, so
//     the panel does not jump;
//   * it finishes when the glasses are still, and only then - a worn,
//     moving head must not be calibrated, because a bias learned from
//     motion is worse than no bias at all.

using System.Numerics;
using RokidDiyStation.Core.Fusion;
using RokidDiyStation.Core.Protocol;
using Xunit;

namespace RokidDiyStation.Core.Tests;

public class SpatialAnchorCalibrationTests
{
    private static readonly Vector3 TrueBias = new(0.02f, -0.01f, 0.005f);
    private static readonly Vector3 Rest = new(0f, 9.81f, 0f);

    /// <summary>One frame at the real stream's 437 Hz.</summary>
    private const ulong FrameNs = 2_287_000UL;

    private static ImuSample Sample(ulong ts, Vector3 gyro, Vector3? accel = null)
        => new(ts, accel ?? Rest, gyro, Vector3.Zero, Worn: true, HostTimestampNs: ts);

    /// <summary>An anchor that has already learned the bias, at rest.</summary>
    private static (SpatialAnchor Anchor, ulong Ts) Calibrated()
    {
        var anchor = new SpatialAnchor();
        var ts = 1_000_000_000UL;
        for (var i = 0; i < 1100; i++)
        {
            anchor.Update(Sample(ts, TrueBias));
            ts += FrameNs;
        }
        return (anchor, ts);
    }

    [Fact]
    public void Recalibrating_Discards_The_Bias_And_Keeps_The_Pose()
    {
        var (anchor, _) = Calibrated();
        Assert.True(anchor.IsGyroCalibrated, "the fixture should be calibrated");
        var samplesBefore = anchor.SampleCount;
        var poseBefore = anchor.HeadOrientation;

        anchor.BeginCalibration();

        Assert.False(anchor.IsGyroCalibrated);
        Assert.True(anchor.IsCalibrating);
        Assert.Equal(0, anchor.CalibrationProgress);
        Assert.Equal(Vector3.Zero, anchor.GyroBias);

        // Only the estimate that is suspected of being wrong is thrown
        // away.  If these two moved, every calibration would also
        // teleport the panel, which is the failure the doc comment on
        // BeginCalibration warns about.
        Assert.Equal(samplesBefore, anchor.SampleCount);
        Assert.Equal(poseBefore, anchor.HeadOrientation);
    }

    [Fact]
    public void Recalibrating_Learns_The_Bias_Again_From_Stillness()
    {
        var (anchor, ts) = Calibrated();
        anchor.BeginCalibration();

        for (var i = 0; i < 400; i++)
        {
            anchor.Update(Sample(ts, TrueBias));
            ts += FrameNs;
        }

        Assert.True(anchor.IsGyroCalibrated);
        Assert.False(anchor.IsCalibrating);
        Assert.InRange(MathF.Abs(anchor.GyroBias.X - TrueBias.X), 0, 1e-3f);
        Assert.InRange(MathF.Abs(anchor.GyroBias.Y - TrueBias.Y), 0, 1e-3f);
    }

    [Fact]
    public void Recalibrating_Does_Not_Finish_While_The_Glasses_Are_Moving()
    {
        var (anchor, ts) = Calibrated();
        anchor.BeginCalibration();

        // Worn and walking: 0.5 rad/s of yaw and a linear acceleration
        // well away from gravity, so the stationary detector rejects
        // every sample.
        for (var i = 0; i < 600; i++)
        {
            anchor.Update(Sample(ts, new Vector3(0.5f, 0f, 0f), new Vector3(5f, 5f, 0f)));
            ts += FrameNs;
        }

        Assert.False(anchor.IsGyroCalibrated,
            "a calibration must not complete from samples taken while the head is moving");
        Assert.True(anchor.IsCalibrating);

        // ...and it completes the moment they are set down.
        for (var i = 0; i < 400; i++)
        {
            anchor.Update(Sample(ts, TrueBias));
            ts += FrameNs;
        }

        Assert.True(anchor.IsGyroCalibrated);
    }
}
