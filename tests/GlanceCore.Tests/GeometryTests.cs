using System.Drawing;
using Glance.Core;

namespace GlanceCore.Tests;

public class GeometryTests
{
    // A simple 3D face model in units of inter-eye distance. +z points away from the camera.
    static readonly (float X, float Y, float Z)[] Model =
    {
        (-0.5f, 0f, 0f),    // right eye (image left)
        (0.5f, 0f, 0f),     // left eye
        (0f, 0.45f, -0.5f), // nose tip sticks out toward the camera
        (-0.4f, 0.9f, 0f),  // mouth right
        (0.4f, 0.9f, 0f),   // mouth left
    };

    static Landmarks Project(float yawDeg, float pitchDeg = 0, float scale = 100, float cx = 320, float cy = 240)
    {
        double y = yawDeg * Math.PI / 180, p = pitchDeg * Math.PI / 180;
        var pts = Model.Select(m =>
        {
            // yaw around Y, then pitch around X
            double x1 = m.X * Math.Cos(y) + m.Z * Math.Sin(y);
            double z1 = -m.X * Math.Sin(y) + m.Z * Math.Cos(y);
            double y2 = m.Y * Math.Cos(p) - z1 * Math.Sin(p);
            double z2 = m.Y * Math.Sin(p) + z1 * Math.Cos(p);
            double d = 6.0 + z2; // camera 6 units away
            return new PointF((float)(cx + scale * 6 * x1 / d), (float)(cy + scale * 6 * y2 / d));
        }).ToArray();
        return new Landmarks(pts[0], pts[1], pts[2], pts[3], pts[4]);
    }

    static DetectedFace Face(float x, float w) => new(new RectangleF(x, 0, w, w), Project(0), 0.9f);

    [Fact]
    public void SelectPrimaryFace_PicksLargest_IgnoresTiny()
    {
        var big = Face(10, 200);
        Assert.Same(big, FaceGeometry.SelectPrimaryFace(new[] { Face(0, 120), big, Face(5, 30) }, 640));
        Assert.Null(FaceGeometry.SelectPrimaryFace(new[] { Face(0, 30) }, 640));
        Assert.Null(FaceGeometry.SelectPrimaryFace(Array.Empty<DetectedFace>(), 640));
    }

    [Theory]
    [InlineData(1280, 90, true)]   // ~1 m from a 720p laptop webcam
    [InlineData(1280, 64, true)]
    [InlineData(1280, 63, false)]
    [InlineData(640, 40, true)]    // floor: YuNet/SFace get unreliable below ~40 px
    [InlineData(640, 39, false)]
    public void SelectPrimaryFace_ScalesMinimumWithFrame(int frameWidth, float faceWidth, bool accepted) =>
        Assert.Equal(accepted, FaceGeometry.SelectPrimaryFace(new[] { Face(0, faceWidth) }, frameWidth) is not null);

    [Fact]
    public void EstimatePose_NoseAtCentroid_IsZero()
    {
        var l = new Landmarks(new(0, 0), new(100, 0), new(50, 45), new(10, 90), new(90, 90));
        var (yaw, pitch) = FaceGeometry.EstimatePose(l);
        Assert.Equal(0f, yaw, 0.001f);
        Assert.Equal(0f, pitch, 0.001f);
    }

    [Fact]
    public void EstimatePose_TurnedHead_HasMatchingSign()
    {
        var neutral = FaceGeometry.EstimatePose(Project(0));
        // In this model a negative yaw rotation swings the nose tip toward image-right.
        Assert.True(Project(-20).Nose.X > Project(0).Nose.X);
        Assert.True(FaceGeometry.EstimatePose(Project(-20)).Yaw > neutral.Yaw + 0.1f);
        Assert.True(FaceGeometry.EstimatePose(Project(20)).Yaw < neutral.Yaw - 0.1f);
        // Negative pitch lifts the nose tip up in the image (looking up).
        Assert.True(Project(0, -20).Nose.Y < Project(0).Nose.Y);
        Assert.True(FaceGeometry.EstimatePose(Project(0, -20)).Pitch < neutral.Pitch - 0.05f);
    }

    [Theory]
    [InlineData(0f, -1f, 0)]
    [InlineData(1f, 0f, 15)]
    [InlineData(0f, 1f, 30)]
    [InlineData(-1f, 0f, 45)]
    public void TickForPose_MapsDirections(float yaw, float pitch, int tick) =>
        Assert.Equal(tick, FaceGeometry.TickForPose(yaw, pitch));

    [Fact]
    public void TickForPose_DeadZone_IsNull() => Assert.Null(FaceGeometry.TickForPose(0.05f, 0.05f));

    // ---------- liveness under realistic webcam noise ----------

    static readonly Random Rng = new(12345);

    static double Gauss(double sd)
    {
        double u1 = 1 - Rng.NextDouble(), u2 = Rng.NextDouble();
        return sd * Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    static PointF Jitter(PointF p, double sd) => new((float)(p.X + Gauss(sd)), (float)(p.Y + Gauss(sd)));

    static Landmarks Noisy(Landmarks l, double sd) =>
        new(Jitter(l.RightEye, sd), Jitter(l.LeftEye, sd), Jitter(l.Nose, sd), Jitter(l.MouthRight, sd), Jitter(l.MouthLeft, sd));

    // A photo is one fixed 2D picture of a frontal face (eye distance ≈ 64 px, typical laptop webcam distance).
    static Landmarks FlatFace() => Project(0, 0, 64);

    static Landmarks Homography(Landmarks l, double angle, double scale, double tilt, double tx)
    {
        PointF H(PointF p)
        {
            double x = p.X - 320, y = p.Y - 240;
            double w = 1 + tilt * x;
            double X = scale * (Math.Cos(angle) * x - Math.Sin(angle) * y) + tx;
            double Y = scale * (Math.Sin(angle) * x + Math.Cos(angle) * y);
            return new PointF((float)(X / w + 320), (float)(Y / w + 240));
        }
        return new Landmarks(H(l.RightEye), H(l.LeftEye), H(l.Nose), H(l.MouthRight), H(l.MouthLeft));
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public void Liveness_StillPhoto_WithWebcamNoise_NeverLive(double sd)
    {
        for (int trial = 0; trial < 30; trial++)
        {
            var live = new LivenessAnalyzer();
            for (int i = 0; i < 120; i++) live.Add(Noisy(FlatFace(), sd));
            Assert.False(live.IsLive, $"trial {trial} sd {sd}");
        }
    }

    [Fact]
    public void Liveness_HandMovedTiltedPhoto_WithNoise_NeverLive()
    {
        for (int trial = 0; trial < 30; trial++)
        {
            var live = new LivenessAnalyzer();
            for (int i = 0; i < 120; i++)
                live.Add(Noisy(Homography(FlatFace(), Math.Sin(i / 5.0) * 0.17, 1 + 0.1 * Math.Sin(i / 7.0),
                    0.0008 * Math.Sin(i / 4.0), Math.Sin(i / 3.0) * 20), 1.0));
            Assert.False(live.IsLive, $"trial {trial}");
        }
    }

    [Fact]
    public void Liveness_RealHeadTurning_WithNoise_IsLive()
    {
        int passes = 0;
        for (int trial = 0; trial < 30; trial++)
        {
            var live = new LivenessAnalyzer();
            for (int i = 0; i < 60; i++) live.Add(Noisy(Project((float)(12 * Math.Sin(i / 8.0)), 0, 64), 1.0));
            if (live.IsLive) passes++;
        }
        Assert.True(passes >= 27, $"only {passes}/30 live");
    }

    [Fact]
    public void Liveness_RealHeadSmallTurns_NoNoise_IsLive()
    {
        var live = new LivenessAnalyzer();
        foreach (var yaw in new[] { 0f, 0, 0, 0, 0, 3, 6, 9, 12, 12, 12, 12, 9, 6, 3 })
            live.Add(Project(yaw));
        Assert.True(live.IsLive);
    }

    [Fact]
    public void Liveness_PerfectlyStillHead_IsNotLive()
    {
        var live = new LivenessAnalyzer();
        for (int i = 0; i < 60; i++) live.Add(Noisy(Project(0, 0, 64), 1.0));
        Assert.False(live.IsLive);
    }

    [Fact]
    public void Liveness_Reset_Clears()
    {
        var live = new LivenessAnalyzer();
        foreach (var yaw in new[] { 0f, 0, 0, 0, 0, 6, 12, 15, 15, 15, 15, 15 }) live.Add(Project(yaw));
        Assert.True(live.IsLive);
        live.Reset();
        Assert.False(live.IsLive);
        for (int i = 0; i < 10; i++) live.Add(Project(0));
        Assert.False(live.IsLive);
    }
}
