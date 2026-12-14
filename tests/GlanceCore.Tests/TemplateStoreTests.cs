using Glance.Core;

namespace GlanceCore.Tests;

/// <summary>Reversible fake so tests can check the file is not plain text.</summary>
sealed class XorProtector : ISecretProtector
{
    public byte[] Protect(byte[] d) => d.Select(b => (byte)(b ^ 0x5A)).ToArray();
    public byte[] Unprotect(byte[] d) => Protect(d);
}

sealed class ThrowingProtector : ISecretProtector
{
    public byte[] Protect(byte[] d) => d;
    public byte[] Unprotect(byte[] d) => throw new System.Security.Cryptography.CryptographicException("bad");
}

public class TemplateStoreTests
{
    static string TempPath() => Path.Combine(Path.GetTempPath(), "glance-test-" + Guid.NewGuid(), "faces.bin");

    [Fact]
    public void SaveLoad_RoundTrips()
    {
        var store = new TemplateStore(TempPath(), new XorProtector());
        store.Save(new[] { new FaceTemplate("Default", new[] { new[] { 0.1f, 0.2f }, new[] { 0.3f, 0.4f } }) });
        var t = Assert.Single(store.Load());
        Assert.Equal("Default", t.Appearance);
        Assert.Equal(0.4f, t.Embeddings[1][1]);
    }

    [Fact]
    public void Save_FileIsProtected()
    {
        var p = TempPath();
        new TemplateStore(p, new XorProtector()).Save(new[] { new FaceTemplate("Default", new[] { new[] { 1f } }) });
        Assert.DoesNotContain("Default", File.ReadAllText(p));
    }

    [Fact]
    public void Load_Missing_IsEmpty() => Assert.Empty(new TemplateStore(TempPath(), new XorProtector()).Load());

    [Fact]
    public void Load_Corrupt_IsEmpty()
    {
        var p = TempPath();
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, new byte[] { 1, 2, 3 });
        Assert.Empty(new TemplateStore(p, new XorProtector()).Load());
    }

    [Fact]
    public void Load_Undecryptable_IsEmpty()
    {
        var p = TempPath();
        new TemplateStore(p, new XorProtector()).Save(new[] { new FaceTemplate("Default", new[] { new[] { 1f } }) });
        Assert.Empty(new TemplateStore(p, new ThrowingProtector()).Load());
    }

    [Fact]
    public void Clear_DeletesFile()
    {
        var p = TempPath();
        var s = new TemplateStore(p, new XorProtector());
        s.Save(new[] { new FaceTemplate("Default", new[] { new[] { 1f } }) });
        s.Clear();
        Assert.False(File.Exists(p));
        s.Clear(); // idempotent
    }

    [Fact]
    public void BestScore_PicksMaxAcrossAppearances()
    {
        var templates = new[]
        {
            new FaceTemplate("Default", new[] { new[] { 1f, 0f } }),
            new FaceTemplate("Glasses", new[] { new[] { 0f, 1f }, new[] { 0.7f, 0.7f } }),
        };
        Assert.Equal(1f, TemplateStore.BestScore(new[] { 0f, 1f }, templates), 0.0001f);
        Assert.Equal(float.NegativeInfinity, TemplateStore.BestScore(new[] { 0f, 1f }, Array.Empty<FaceTemplate>()));
    }
}
