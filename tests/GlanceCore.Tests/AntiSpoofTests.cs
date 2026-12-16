using Glance.Core;

namespace GlanceCore.Tests;

public class AntiSpoofTests
{
    // A healthy live-face reading: sharp, little glare, normal colour spread, no screen pattern.
    static SpoofFeatures Real => new(Sharpness: 180, SpecularRatio: 0.01f, SaturationStd: 45, ScreenEnergy: 0.03f);

    [Fact]
    public void Score_RealFace_IsLow() => Assert.True(AntiSpoof.Score(Real) < 0.3f, $"{AntiSpoof.Score(Real)}");

    [Fact]
    public void Score_GlossyPrint_IsHigh()
    {
        // Low texture, strong glare, flat colour.
        var f = new SpoofFeatures(Sharpness: 25, SpecularRatio: 0.20f, SaturationStd: 10, ScreenEnergy: 0.05f);
        Assert.True(AntiSpoof.Score(f) >= 0.6f, $"{AntiSpoof.Score(f)}");
    }

    [Fact]
    public void Score_PhoneScreen_IsHigh()
    {
        // A screen: moiré energy and some glare, slightly flat colour.
        var f = new SpoofFeatures(Sharpness: 90, SpecularRatio: 0.12f, SaturationStd: 18, ScreenEnergy: 0.33f);
        Assert.True(AntiSpoof.Score(f) >= 0.6f, $"{AntiSpoof.Score(f)}");
    }

    [Fact]
    public void Score_RealFaceInDimLight_StaysBelowBlock()
    {
        // One cue off (a bit soft) must not block a real face on its own.
        var f = Real with { Sharpness = 40 };
        Assert.True(AntiSpoof.Score(f) < 0.6f, $"{AntiSpoof.Score(f)}");
    }

    [Fact]
    public void Score_IsInRange()
    {
        var worst = new SpoofFeatures(0, 1, 0, 1);
        Assert.InRange(AntiSpoof.Score(worst), 0f, 1f);
        Assert.InRange(AntiSpoof.Score(Real), 0f, 1f);
    }

    [Fact]
    public void LooksReal_NoMeasurements_IsReal() =>
        Assert.True(AntiSpoof.LooksReal(new[] { float.NaN, float.NaN }, 0.6f));

    [Fact]
    public void LooksReal_MostFramesFake_IsNotReal() =>
        Assert.False(AntiSpoof.LooksReal(new[] { 0.7f, 0.8f, 0.75f, 0.2f }, 0.6f));

    [Fact]
    public void LooksReal_MostFramesReal_IsReal() =>
        Assert.True(AntiSpoof.LooksReal(new[] { 0.2f, 0.1f, 0.3f, 0.9f }, 0.6f));

    [Fact]
    public void LooksReal_IgnoresUnmeasuredFrames() =>
        Assert.False(AntiSpoof.LooksReal(new[] { float.NaN, 0.8f, 0.9f }, 0.6f));
}
