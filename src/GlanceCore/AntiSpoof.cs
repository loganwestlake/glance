namespace Glance.Core;

/// <summary>
/// Passive, single-frame cues that separate a real face from a printed photo or a phone/monitor screen.
/// No movement is required. These are heuristics, not a trained network: they catch obvious photos and
/// screens, not a high-quality print in perfect light or a video. The thresholds are starting points and
/// are meant to be calibrated against real numbers from the diagnostic (GlanceTray --spoofcheck).
/// </summary>
public readonly record struct SpoofFeatures(
    float Sharpness,       // variance of the Laplacian of the face crop; low = blurred print/screen
    float SpecularRatio,   // share of bright, low-colour pixels; high = glare off paper/glass
    float SaturationStd,   // spread of colour; low = flat print/compressed screen
    float ScreenEnergy);   // regular high-frequency (moiré) energy; high = a screen

public static class AntiSpoof
{
    // Calibration points (tune from real captures). Each cue maps to a 0..1 "looks fake" value.
    public const float SharpFloor = 60f;     // below this the crop is too smooth for live skin
    public const float SpecFloor = 0.04f;    // glare share where suspicion starts
    public const float SpecCap = 0.22f;      // glare share that is clearly a reflection
    public const float SatFloor = 22f;       // colour spread below this is flat like print
    public const float ScreenFloor = 0.12f;  // moiré energy where a screen becomes likely
    public const float ScreenCap = 0.35f;

    /// <summary>0 (clearly real) … 1 (clearly a photo/screen).</summary>
    public static float Score(SpoofFeatures f)
    {
        float sharp = Clamp01((SharpFloor - f.Sharpness) / SharpFloor);
        float spec = Clamp01((f.SpecularRatio - SpecFloor) / (SpecCap - SpecFloor));
        float sat = Clamp01((SatFloor - f.SaturationStd) / SatFloor);
        float screen = Clamp01((f.ScreenEnergy - ScreenFloor) / (ScreenCap - ScreenFloor));
        // Half from the strongest single cue (a clear reflection or moiré pattern is damning on its own),
        // half from the average (so one soft reading from bad light doesn't flag a real face).
        float max = Math.Max(Math.Max(spec, screen), Math.Max(sharp, sat));
        float mean = (sharp + spec + sat + screen) / 4f;
        return 0.5f * max + 0.5f * mean;
    }

    /// <summary>
    /// Verdict over the frames of one attempt: real unless the typical (median) frame scores at or above the
    /// threshold. Frames with no measurement (NaN) are ignored; if nothing could be measured, it is not blocked
    /// (the real user is never locked out over a measurement we couldn't take — the PIN stays as the fallback).
    /// </summary>
    public static bool LooksReal(IEnumerable<float> spoofScores, float threshold)
    {
        var scored = spoofScores.Where(float.IsFinite).OrderBy(x => x).ToArray();
        if (scored.Length == 0) return true;
        float median = scored[scored.Length / 2];
        return median < threshold;
    }

    static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);
}
