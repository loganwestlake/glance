using System.Drawing;

namespace Glance.Core;

/// <summary>The five YuNet landmarks, in raw (non-mirrored) camera image coordinates.</summary>
public readonly record struct Landmarks(PointF RightEye, PointF LeftEye, PointF Nose, PointF MouthRight, PointF MouthLeft)
{
    public float EyeDistance => Distance(RightEye, LeftEye);

    internal static float Distance(PointF a, PointF b)
    {
        float dx = a.X - b.X, dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}

public sealed record DetectedFace(RectangleF Box, Landmarks Landmarks, float Score);

public static class FaceGeometry
{
    /// <summary>Below this the detector and recognizer become unreliable.</summary>
    public const float MinFaceWidthPx = 40f;
    /// <summary>A face must span at least this share of the frame width (≈1.3 m from a typical laptop webcam).</summary>
    public const float MinFaceFraction = 0.05f;

    public static float MinFaceWidth(int frameWidth) => Math.Max(MinFaceWidthPx, frameWidth * MinFaceFraction);

    /// <summary>Largest face wins; faces too small for this frame size are ignored.</summary>
    public static DetectedFace? SelectPrimaryFace(IEnumerable<DetectedFace> faces, int frameWidth)
    {
        float min = MinFaceWidth(frameWidth);
        return faces.Where(f => f.Box.Width >= min)
                    .OrderByDescending(f => f.Box.Width * f.Box.Height)
                    .FirstOrDefault();
    }

    /// <summary>
    /// Rough head direction: offset of the nose tip from the centroid of the eyes and mouth corners,
    /// divided by the eye distance. Yaw &gt; 0 = nose moved right in the raw image; pitch &lt; 0 = nose moved up.
    /// Callers subtract a neutral pose captured while the user looks straight ahead.
    /// </summary>
    public static (float Yaw, float Pitch) EstimatePose(Landmarks l)
    {
        float ied = l.EyeDistance;
        if (ied < 1e-3f) return (0, 0);
        float cx = (l.RightEye.X + l.LeftEye.X + l.MouthRight.X + l.MouthLeft.X) / 4f;
        float cy = (l.RightEye.Y + l.LeftEye.Y + l.MouthRight.Y + l.MouthLeft.Y) / 4f;
        return ((l.Nose.X - cx) / ied, (l.Nose.Y - cy) / ied);
    }

    /// <summary>
    /// Which ring tick a head direction points at: 0 = top, increasing clockwise.
    /// Null while the head is near neutral. Mirror yaw (pass -yaw) when the preview is mirrored.
    /// </summary>
    public static int? TickForPose(float yaw, float pitch, int tickCount = 60, float deadZone = 0.12f)
    {
        if (MathF.Sqrt(yaw * yaw + pitch * pitch) < deadZone) return null;
        double theta = Math.Atan2(yaw, -pitch); // 0 at top, +π/2 at right
        if (theta < 0) theta += 2 * Math.PI;
        return (int)Math.Round(theta / (2 * Math.PI) * tickCount) % tickCount;
    }
}
