using System.Drawing;
using Glance.Core;

namespace GlanceCore.Tests;

public class EnrollmentTests
{
    // Same 3D head model as GeometryTests; returns raw (non-mirrored) camera landmarks.
    static Landmarks Head(double yawDeg, double pitchDeg) => Head(yawDeg, pitchDeg, 600, 0);

    static readonly Random Rng = new(4242);
    static double Gauss(double sd) => sd * Math.Sqrt(-2 * Math.Log(1 - Rng.NextDouble())) * Math.Cos(2 * Math.PI * Rng.NextDouble());

    /// <param name="scale">600 → eye distance ≈ 100 px (close); 240 → ≈ 40 px (sitting back from a laptop).</param>
    static Landmarks Head(double yawDeg, double pitchDeg, double scale, double noisePx)
    {
        double y = yawDeg * Math.PI / 180, p = pitchDeg * Math.PI / 180;
        (double X, double Y, double Z)[] m = { (-0.5, 0, 0), (0.5, 0, 0), (0, 0.45, -0.5), (-0.4, 0.9, 0), (0.4, 0.9, 0) };
        var pts = m.Select(v =>
        {
            double x1 = v.X * Math.Cos(y) + v.Z * Math.Sin(y);
            double z1 = -v.X * Math.Sin(y) + v.Z * Math.Cos(y);
            double y2 = v.Y * Math.Cos(p) - z1 * Math.Sin(p);
            double z2 = v.Y * Math.Sin(p) + z1 * Math.Cos(p);
            double d = 6 + z2;
            return new PointF((float)(320 + scale * x1 / d + Gauss(noisePx)), (float)(240 + scale * y2 / d + Gauss(noisePx)));
        }).ToArray();
        return new Landmarks(pts[0], pts[1], pts[2], pts[3], pts[4]);
    }

    static int embedCalls;
    static float[] FakeEmbed() { embedCalls++; return new float[128]; }

    static void Calibrate(EnrollmentTracker t)
    {
        for (int i = 0; i < EnrollmentTracker.NeutralFrames; i++) t.Add(Head(0, 0), FakeEmbed);
    }

    [Fact]
    public void Calibration_TakesNeutralFrames_AndNoTicks()
    {
        var t = new EnrollmentTracker();
        for (int i = 0; i < EnrollmentTracker.NeutralFrames - 1; i++) t.Add(Head(0, 0), FakeEmbed);
        Assert.False(t.IsCalibrated);
        t.Add(Head(0, 0), FakeEmbed);
        Assert.True(t.IsCalibrated);
        Assert.Equal(0, t.LitCount);
        Assert.InRange(t.Embeddings.Count, 1, 3);
    }

    [Fact]
    public void FullHeadCircle_CompletesPass()
    {
        var t = new EnrollmentTracker();
        Calibrate(t);
        for (int a = 0; a < 360; a += 3)
        {
            double rad = a * Math.PI / 180;
            t.Add(Head(-20 * Math.Sin(rad), -15 * Math.Cos(rad)), FakeEmbed);
        }
        Assert.True(t.IsComplete);
        Assert.True(t.LitCount >= EnrollmentTracker.CompleteTicks);
        Assert.InRange(t.Embeddings.Count, 10, EnrollmentTracker.MaxEmbeddings);
    }

    [Fact]
    public void FarAwayNoisyFace_FullHeadCircle_CompletesPass()
    {
        // Eye distance ~40 px with ~0.8 px landmark jitter: a laptop user sitting back at a normal distance.
        int completed = 0;
        for (int trial = 0; trial < 10; trial++)
        {
            var t = new EnrollmentTracker();
            for (int i = 0; i < EnrollmentTracker.NeutralFrames; i++) t.Add(Head(0, 0, 240, 0.8), FakeEmbed);
            for (int lap = 0; lap < 2 && !t.IsComplete; lap++)
                for (int a = 0; a < 360; a += 4)
                {
                    double rad = a * Math.PI / 180;
                    t.Add(Head(-18 * Math.Sin(rad), -12 * Math.Cos(rad), 240, 0.8), FakeEmbed);
                }
            if (t.IsComplete) completed++;
        }
        Assert.True(completed >= 9, $"only {completed}/10 completed");
    }

    [Fact]
    public void FarAwayNoisyFace_HeldStill_DoesNotFillRing()
    {
        // Jitter alone must not light the ring (otherwise setup would "complete" without moving).
        var t = new EnrollmentTracker();
        for (int i = 0; i < 300; i++) t.Add(Head(0, 0, 240, 0.8), FakeEmbed);
        Assert.True(t.LitCount <= 10, $"{t.LitCount} ticks lit by noise");
    }

    [Fact]
    public void StillHead_NeverCompletes()
    {
        var t = new EnrollmentTracker();
        for (int i = 0; i < 200; i++) t.Add(Head(0, 0), FakeEmbed);
        Assert.False(t.IsComplete);
        Assert.Equal(0, t.LitCount);
    }

    [Fact]
    public void TurningToUsersRight_LightsRightSideOfMirroredRing()
    {
        var t = new EnrollmentTracker();
        Calibrate(t);
        // Turning to the user's right swings the nose to raw image-left; the mirrored preview shows it on the right.
        var raw = Head(20, 0);
        Assert.True(raw.Nose.X < Head(0, 0).Nose.X);
        var lit = new List<int>();
        for (int i = 0; i < 5; i++) lit.AddRange(t.Add(raw, FakeEmbed)); // a person holds a turn for a moment
        Assert.Contains(15, lit);
        Assert.True(t.Lit[15]);
        Assert.False(t.Lit[45]);
    }

    [Fact]
    public void LookingUp_LightsTop()
    {
        var t = new EnrollmentTracker();
        Calibrate(t);
        for (int i = 0; i < 5; i++) t.Add(Head(0, -15), FakeEmbed);
        Assert.True(t.Lit[0]);
        Assert.False(t.Lit[30]);
    }

    [Fact]
    public void EmbedderNotCalledForAlreadyCoveredSectors()
    {
        var t = new EnrollmentTracker();
        Calibrate(t);
        for (int i = 0; i < 5; i++) t.Add(Head(20, 0), FakeEmbed);
        int before = embedCalls;
        for (int i = 0; i < 20; i++) t.Add(Head(20, 0), FakeEmbed);
        Assert.Equal(before, embedCalls);
    }
}

public class FriendlyTextTests
{
    [Theory]
    [InlineData(AuthReasons.Ok, "Recognized")]
    [InlineData(AuthReasons.NotRecognized, "Face not recognized")]
    [InlineData(AuthReasons.NoCamera, "Camera unavailable")]
    [InlineData(AuthReasons.PasswordChanged, "Your password changed — open Glance to update it")]
    [InlineData("SomethingNew", "Something went wrong")]
    public void ForReason_MapsKnownAndUnknown(string reason, string text) =>
        Assert.Equal(text, FriendlyText.ForReason(reason));
}
