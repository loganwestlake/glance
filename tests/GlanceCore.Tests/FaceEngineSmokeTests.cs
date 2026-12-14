using Glance.Core;
using OpenCvSharp;

namespace GlanceCore.Tests;

/// <summary>Runs only where GLANCE_MODELS points at the ONNX models and OpenCV natives exist (Windows CI).</summary>
public class FaceEngineSmokeTests
{
    static string? Models => Environment.GetEnvironmentVariable("GLANCE_MODELS");

    [Fact]
    public void BlankFrame_HasNoFaces()
    {
        if (Models is null) return;
        using var engine = new FaceEngine(Models);
        using var frame = new Mat(720, 1280, MatType.CV_8UC3, Scalar.All(30));
        Assert.Empty(engine.Detect(frame));
    }

    [Fact]
    public void Embed_Returns128Floats()
    {
        if (Models is null) return;
        using var engine = new FaceEngine(Models);
        using var frame = new Mat(480, 640, MatType.CV_8UC3, Scalar.All(128));
        var face = new DetectedFace(new(200, 150, 200, 200),
            new Landmarks(new(260, 220), new(340, 220), new(300, 270), new(270, 310), new(330, 310)), 0.9f);
        Assert.Equal(128, engine.Embed(frame, face).Length);
    }

    [Fact]
    public void MissingModels_Throws() =>
        Assert.Throws<FileNotFoundException>(() => new FaceEngine(Path.GetTempPath()));
}
