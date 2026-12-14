using System.Drawing;

namespace Glance.Core;

/// <summary>
/// Planarity test against photos and screens. Any picture of a face on a flat surface, however it is moved
/// or tilted, maps between frames by a homography. Fit the homography on the eyes and mouth corners of two
/// frames and see where it sends the nose tip: on a real 3D head the nose lands off that prediction as soon
/// as the head turns a little. Residuals are measured in eye distances.
/// </summary>
public sealed class LivenessAnalyzer
{
    public const float ParallaxThreshold = 0.05f;
    public const int RequiredPairs = 2;
    const int Window = 30;

    readonly List<Landmarks> _frames = new();

    /// <summary>Largest residual seen so far.</summary>
    public float Parallax { get; private set; }
    public int PairsAboveThreshold { get; private set; }
    public bool IsLive => PairsAboveThreshold >= RequiredPairs;

    public void Reset()
    {
        _frames.Clear();
        Parallax = 0;
        PairsAboveThreshold = 0;
    }

    public void Add(Landmarks l)
    {
        foreach (var prev in _frames)
        {
            float r = Residual(prev, l);
            if (r > Parallax) Parallax = r;
            if (r >= ParallaxThreshold) PairsAboveThreshold++;
        }
        _frames.Add(l);
        if (_frames.Count > Window) _frames.RemoveAt(0);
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
