using System.Drawing;

namespace Glance.Core;

/// <summary>
/// Planarity test against photos and screens. Any picture of a face on a flat surface, however it is moved
/// or tilted, maps between frames by a homography. Fit the homography on the eyes and mouth corners and see
/// where it sends the nose tip: on a real 3D head the nose lands off that prediction once the head turns.
/// <para>
/// Webcam landmarks jitter by a pixel or so, which alone produces residuals of a few percent of the eye
/// distance. So the test (1) compares against a reference averaged over the first frames, (2) smooths the
/// current landmarks over 3 frames, (3) sets the bar at the larger of a fixed threshold and twice the
/// measured frame-to-frame noise of this attempt, (4) requires the head to have actually turned, and
/// (5) requires that for several frames in a row.
/// </para>
/// </summary>
public sealed class LivenessAnalyzer
{
    public const float ParallaxThreshold = 0.05f;
    public const float NoiseFactor = 2.0f;
    public const float MinYawChange = 0.04f;
    public const int ReferenceFrames = 5;
    public const int SmoothFrames = 3;
    public const int RequiredConsecutive = 4;

    readonly List<Landmarks> _raw = new();
    readonly List<float> _frameNoise = new();
    Landmarks? _reference;
    float _referenceYaw;
    int _run;

    /// <summary>Largest smoothed residual against the reference so far (eye distances).</summary>
    public float Parallax { get; private set; }
    public bool IsLive { get; private set; }

    public void Reset()
    {
        _raw.Clear();
        _frameNoise.Clear();
        _reference = null;
        _run = 0;
        Parallax = 0;
        IsLive = false;
    }

    public void Add(Landmarks l)
    {
        if (_raw.Count > 0) _frameNoise.Add(Residual(_raw[^1], l));
        _raw.Add(l);
        if (IsLive) return;

        if (_reference is null)
        {
            if (_raw.Count < ReferenceFrames) return;
            _reference = Average(_raw, 0, ReferenceFrames);
            _referenceYaw = FaceGeometry.EstimatePose(_reference.Value).Yaw;
            return;
        }

        var smoothed = Average(_raw, _raw.Count - SmoothFrames, SmoothFrames);
        float r = Residual(_reference.Value, smoothed);
        Parallax = Math.Max(Parallax, r);
        float bar = Math.Max(ParallaxThreshold, NoiseFactor * Median(_frameNoise));
        bool turned = MathF.Abs(FaceGeometry.EstimatePose(smoothed).Yaw - _referenceYaw) >= MinYawChange;
        _run = r >= bar && turned ? _run + 1 : 0;
        if (_run >= RequiredConsecutive) IsLive = true;
    }

    static Landmarks Average(List<Landmarks> frames, int start, int count)
    {
        start = Math.Max(0, start);
        int n = Math.Min(count, frames.Count - start);
        PointF Avg(Func<Landmarks, PointF> pick)
        {
            float x = 0, y = 0;
            for (int i = start; i < start + n; i++) { var p = pick(frames[i]); x += p.X; y += p.Y; }
            return new PointF(x / n, y / n);
        }
        return new Landmarks(Avg(f => f.RightEye), Avg(f => f.LeftEye), Avg(f => f.Nose), Avg(f => f.MouthRight), Avg(f => f.MouthLeft));
    }

    static float Median(List<float> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.ToArray();
        Array.Sort(sorted);
        return sorted[sorted.Length / 2];
    }

    /// <summary>Distance between the nose in <paramref name="b"/> and where a planar mapping from a predicts it.</summary>
    public static float Residual(Landmarks a, Landmarks b)
    {
        var src = new[] { a.RightEye, a.LeftEye, a.MouthLeft, a.MouthRight };
        var dst = new[] { b.RightEye, b.LeftEye, b.MouthLeft, b.MouthRight };
        var h = Homography(src, dst);
        if (h is null) return 0f;
        var p = Apply(h, a.Nose);
        float ied = b.EyeDistance;
        return ied < 1e-3f ? 0f : Landmarks.Distance(p, b.Nose) / ied;
    }

    static PointF Apply(double[] h, PointF p)
    {
        double w = h[6] * p.X + h[7] * p.Y + 1;
        return new PointF((float)((h[0] * p.X + h[1] * p.Y + h[2]) / w), (float)((h[3] * p.X + h[4] * p.Y + h[5]) / w));
    }

    /// <summary>Exact homography from 4 point pairs (h33 = 1). Null when degenerate.</summary>
    internal static double[]? Homography(PointF[] s, PointF[] d)
    {
        var m = new double[8, 9];
        for (int i = 0; i < 4; i++)
        {
            double x = s[i].X, y = s[i].Y, u = d[i].X, v = d[i].Y;
            int r = 2 * i;
            m[r, 0] = x; m[r, 1] = y; m[r, 2] = 1; m[r, 6] = -u * x; m[r, 7] = -u * y; m[r, 8] = u;
            m[r + 1, 3] = x; m[r + 1, 4] = y; m[r + 1, 5] = 1; m[r + 1, 6] = -v * x; m[r + 1, 7] = -v * y; m[r + 1, 8] = v;
        }
        // Gaussian elimination with partial pivoting.
        for (int c = 0; c < 8; c++)
        {
            int piv = c;
            for (int r = c + 1; r < 8; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[piv, c])) piv = r;
            if (Math.Abs(m[piv, c]) < 1e-9) return null;
            if (piv != c) for (int k = 0; k < 9; k++) (m[c, k], m[piv, k]) = (m[piv, k], m[c, k]);
            for (int r = 0; r < 8; r++)
            {
                if (r == c) continue;
                double f = m[r, c] / m[c, c];
                for (int k = c; k < 9; k++) m[r, k] -= f * m[c, k];
            }
        }
        var h = new double[8];
        for (int i = 0; i < 8; i++) h[i] = m[i, 8] / m[i, i];
        return h;
    }
}
