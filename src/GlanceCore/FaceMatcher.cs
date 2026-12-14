namespace Glance.Core;

public static class FaceMatcher
{
    public const int BestFrames = 5;
    public const int RequiredMatches = 3;

    public static float Cosine(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) throw new ArgumentException("Embedding sizes differ.");
        double dot = 0, na = 0, nb = 0;
        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            na += a[i] * a[i];
            nb += b[i] * b[i];
        }
        if (na == 0 || nb == 0) return 0f;
        return (float)(dot / (Math.Sqrt(na) * Math.Sqrt(nb)));
    }

    public static float Cosine(float[] a, float[] b) => Cosine(a.AsSpan(), b.AsSpan());

    public static float Threshold(Strictness s) => s switch
    {
        Strictness.Low => 0.30f,
        Strictness.High => 0.42f,
        _ => 0.363f,
    };

    /// <summary>Take the best 5 frame scores; accept when at least 3 reach the threshold.</summary>
    public static bool Decide(IEnumerable<float> frameBestScores, Strictness s)
    {
        float t = Threshold(s);
        return frameBestScores.OrderByDescending(x => x).Take(BestFrames).Count(x => x >= t) >= RequiredMatches;
    }
}
