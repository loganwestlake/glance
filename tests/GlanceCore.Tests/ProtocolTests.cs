using System.Text.Json;
using Glance.Core;

namespace GlanceCore.Tests;

public class ProtocolTests
{
    [Fact]
    public async Task RoundTrip_PreservesMessage()
    {
        var ms = new MemoryStream();
        await PipeProtocol.WriteAsync(ms, new AuthResult(true, AuthReasons.Ok, "logan", "PC", "pw"), default);
        ms.Position = 0;
        using var doc = await PipeProtocol.ReadAsync(ms, default);
        var r = doc.Deserialize<AuthResult>(PipeProtocol.Json)!;
        Assert.True(r.Success);
        Assert.Equal("Ok", r.Reason);
        Assert.Equal("logan", r.User);
        Assert.Equal("pw", r.Password);
    }

    [Fact]
    public async Task WireFormat_IsLittleEndianLengthPrefixedUtf8Json()
    {
        var ms = new MemoryStream();
        await PipeProtocol.WriteAsync(ms, new Request("GetStatus", null), default);
        var bytes = ms.ToArray();
        int len = BitConverter.ToInt32(bytes, 0);
        Assert.Equal(bytes.Length - 4, len);
        var json = System.Text.Encoding.UTF8.GetString(bytes, 4, len);
        Assert.Contains("\"type\":\"GetStatus\"", json);
    }

    [Fact]
    public async Task ReadMessage_Oversized_Throws()
    {
        var ms = new MemoryStream();
        ms.Write(BitConverter.GetBytes(PipeProtocol.MaxMessageBytes + 1));
        ms.Write(new byte[16]);
        ms.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => PipeProtocol.ReadAsync(ms, default));
    }

    [Fact]
    public async Task ReadMessage_NegativeLength_Throws()
    {
        var ms = new MemoryStream(BitConverter.GetBytes(-5));
        await Assert.ThrowsAsync<InvalidDataException>(() => PipeProtocol.ReadAsync(ms, default));
    }

    [Fact]
    public async Task ReadMessage_Truncated_ThrowsEndOfStream()
    {
        var ms = new MemoryStream();
        ms.Write(BitConverter.GetBytes(100));
        ms.Write(new byte[10]);
        ms.Position = 0;
        await Assert.ThrowsAsync<EndOfStreamException>(() => PipeProtocol.ReadAsync(ms, default));
    }

    [Fact]
    public async Task ReadMessage_NotJson_ThrowsInvalidData()
    {
        var ms = new MemoryStream();
        var payload = "not json"u8.ToArray();
        ms.Write(BitConverter.GetBytes(payload.Length));
        ms.Write(payload);
        ms.Position = 0;
        await Assert.ThrowsAsync<InvalidDataException>(() => PipeProtocol.ReadAsync(ms, default));
    }
}

public class ControlMessageTests
{
    static float[] Emb(float v = 0.1f) => Enumerable.Repeat(v, 128).ToArray();

    [Fact]
    public void SaveTemplates_Valid() =>
        Assert.True(new SaveTemplatesBody("Default", new[] { Emb(), Emb() }).IsValid());

    [Theory]
    [InlineData("Glasses")]
    [InlineData("")]
    public void SaveTemplates_UnknownAppearance_Invalid(string name) =>
        Assert.False(new SaveTemplatesBody(name, new[] { Emb() }).IsValid());

    [Fact]
    public void SaveTemplates_WrongLength_Invalid() =>
        Assert.False(new SaveTemplatesBody("Default", new[] { new float[127] }).IsValid());

    [Fact]
    public void SaveTemplates_NaN_Invalid() =>
        Assert.False(new SaveTemplatesBody("Default", new[] { Emb(float.NaN) }).IsValid());

    [Fact]
    public void SaveTemplates_Empty_Invalid() =>
        Assert.False(new SaveTemplatesBody("Default", Array.Empty<float[]>()).IsValid());

    [Fact]
    public async Task SaveTemplates_MaxEmbeddings_FitInOneMessage()
    {
        var body = new SaveTemplatesBody("Default", Enumerable.Range(0, SaveTemplatesBody.MaxEmbeddings).Select(_ => Enumerable.Range(0, 128).Select(i => -0.0876543f - i * 1.234567e-5f).ToArray()).ToArray());
        var ms = new MemoryStream();
        await PipeProtocol.WriteAsync(ms, new Request(ControlTypes.SaveTemplates, PipeProtocol.ToElement(body)), default);
        ms.Position = 0;
        var req = await PipeProtocol.ReadAsync<Request>(ms, default);
        Assert.Equal(SaveTemplatesBody.MaxEmbeddings, req.Body!.Value.Deserialize<SaveTemplatesBody>(PipeProtocol.Json)!.Embeddings.Length);
    }
}
