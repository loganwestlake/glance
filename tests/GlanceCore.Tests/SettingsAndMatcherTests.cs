using Glance.Core;

namespace GlanceCore.Tests;

public class SettingsTests
{
    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var s = GlanceSettings.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json"));
        Assert.True(s.Enabled);
        Assert.Equal(Strictness.Standard, s.Strictness);
        Assert.True(s.RequireLiveness);
        Assert.True(s.AutoAttempt);
        Assert.Equal(4000, s.AttemptTimeoutMs);
        Assert.Equal(0, s.CameraIndex);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        var p = Path.GetTempFileName();
        File.WriteAllText(p, "{{{ nope");
        Assert.Equal(4000, GlanceSettings.Load(p).AttemptTimeoutMs);
    }

    [Fact]
    public void SaveLoad_RoundTrips()
    {
        var p = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        new GlanceSettings { Strictness = Strictness.High, AttemptTimeoutMs = 6000, Enabled = false }.Save(p);
        var s = GlanceSettings.Load(p);
        Assert.Equal(Strictness.High, s.Strictness);
        Assert.Equal(6000, s.AttemptTimeoutMs);
        Assert.False(s.Enabled);
    }

    [Fact]
    public void Normalize_ClampsTimeout()
    {
        var s = new GlanceSettings { AttemptTimeoutMs = 50, CameraIndex = -3 }.Normalized();
        Assert.Equal(1000, s.AttemptTimeoutMs);
        Assert.Equal(0, s.CameraIndex);
        Assert.Equal(15000, new GlanceSettings { AttemptTimeoutMs = 999999 }.Normalized().AttemptTimeoutMs);
    }
}

public class FaceMatcherTests
{
    [Fact]
    public void Cosine_Identical_IsOne() =>
        Assert.Equal(1f, FaceMatcher.Cosine(new[] { 1f, 2f, 3f }, new[] { 1f, 2f, 3f }), 0.0001f);

    [Fact]
    public void Cosine_Orthogonal_IsZero() =>
        Assert.Equal(0f, FaceMatcher.Cosine(new[] { 1f, 0f }, new[] { 0f, 1f }), 0.0001f);

    [Fact]
    public void Cosine_ZeroVector_IsZero() =>
        Assert.Equal(0f, FaceMatcher.Cosine(new[] { 0f, 0f }, new[] { 0f, 1f }));

    [Fact]
    public void Thresholds_AreStrict()
    {
        // Raised to keep out family members, who score higher than strangers but below these bars.
        Assert.Equal(0.38f, FaceMatcher.Threshold(Strictness.Low));
        Assert.Equal(0.46f, FaceMatcher.Threshold(Strictness.Standard));
        Assert.Equal(0.52f, FaceMatcher.Threshold(Strictness.High));
    }

    [Fact]
    public void Decide_FourOfBestSix_Accepts() =>
        Assert.True(FaceMatcher.Decide(new[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.1f, 0.1f }, Strictness.Standard));

    [Fact]
    public void Decide_ThreeOfSix_Rejects() =>
        Assert.False(FaceMatcher.Decide(new[] { 0.5f, 0.5f, 0.5f, 0.1f, 0.1f, 0.1f }, Strictness.Standard));

    [Fact]
    public void Decide_FewerThanFourFrames_Rejects() =>
        Assert.False(FaceMatcher.Decide(new[] { 0.9f, 0.9f, 0.9f }, Strictness.Low));

    [Fact]
    public void Decide_BrotherNearMiss_Rejects() =>
        // A sibling: close, but not over the Standard bar.
        Assert.False(FaceMatcher.Decide(new[] { 0.44f, 0.43f, 0.45f, 0.44f, 0.42f, 0.43f }, Strictness.Standard));

    [Fact]
    public void Decide_UsesBestSixOfMany() =>
        Assert.True(FaceMatcher.Decide(new[] { 0.1f, 0.1f, 0.1f, 0.5f, 0.5f, 0.5f, 0.5f, 0.1f }, Strictness.Standard));
}
