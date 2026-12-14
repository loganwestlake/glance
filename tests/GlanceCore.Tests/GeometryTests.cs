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
        Assert.Same(big, FaceGeometry.SelectPrimaryFace(new[] { Face(0, 120), big, Face(5, 40) }));
        Assert.Null(FaceGeometry.SelectPrimaryFace(new[] { Face(0, 79) }));
        Assert.Null(FaceGeometry.SelectPrimaryFace(Array.Empty<DetectedFace>()));
    }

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

    [Fact]
    public void Liveness_FlatPhotoUnderPerspective_IsNotLive()
    {
        var flat = Project(0);
        var rng = new Random(7);
        var live = new LivenessAnalyzer();
        for (int i = 0; i < 30; i++)
        {
            // Photo waved around: rotation, scale, translation and perspective tilt + 0.5px noise.
            double a = (rng.NextDouble() - 0.5) * 0.6, s = 0.8 + rng.NextDouble() * 0.4;
            double px = (rng.NextDouble() - 0.5) * 0.0015, py = (rng.NextDouble() - 0.5) * 0.0015;
            double tx = rng.Next(-60, 60), ty = rng.Next(-40, 40);
            PointF H(PointF p)
            {
                double x = p.X - 320, y = p.Y - 240;
                double w = 1 + px * x + py * y;
                double X = s * (Math.Cos(a) * x - Math.Sin(a) * y) + tx;
                double Y = s * (Math.Sin(a) * x + Math.Cos(a) * y) + ty;
                return new PointF((float)(X / w + 320 + (rng.NextDouble() - 0.5)), (float)(Y / w + 240 + (rng.NextDouble() - 0.5)));
            }
            live.Add(new Landmarks(H(flat.RightEye), H(flat.LeftEye), H(flat.Nose), H(flat.MouthRight), H(flat.MouthLeft)));
        }
        Assert.False(live.IsLive);
    }

    [Fact]
    public void Liveness_RealHeadSmallTurns_IsLive()
    {
        var live = new LivenessAnalyzer();
        foreach (var yaw in new[] { 0f, 3f, 6f, 9f, 6f, 3f, 0f, -3f, -6f, -9f })
            live.Add(Project(yaw));
        Assert.True(live.IsLive);
    }

    [Fact]
    public void Liveness_PerfectlyStillHead_IsNotLiveYet()
    {
        var live = new LivenessAnalyzer();
        for (int i = 0; i < 10; i++) live.Add(Project(0));
        Assert.False(live.IsLive);
    }

    [Fact]
    public void Liveness_Reset_Clears()
    {
        var live = new LivenessAnalyzer();
        foreach (var yaw in new[] { -10f, 10f, -10f, 10f }) live.Add(Project(yaw));
        Assert.True(live.IsLive);
        live.Reset();
        Assert.False(live.IsLive);
    }
}
