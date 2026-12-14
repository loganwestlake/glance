using System.Security.Cryptography;
using System.Text.Json;

namespace Glance.Core;

/// <summary>Encrypts data at rest. On Windows this is DPAPI with LocalMachine scope.</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] data);
    byte[] Unprotect(byte[] data);
}

/// <summary>One enrolled appearance (e.g. "Default", "Alternate"): face embeddings only, never images.</summary>
public sealed record FaceTemplate(string Appearance, float[][] Embeddings);

public sealed class TemplateStore
{
    readonly string _path;
    readonly ISecretProtector _protector;

    public TemplateStore(string path, ISecretProtector protector)
    {
        _path = path;
        _protector = protector;
    }

    /// <summary>Missing, corrupt or undecryptable file gives an empty list.</summary>
    public IReadOnlyList<FaceTemplate> Load()
    {
        try
        {
            if (!File.Exists(_path)) return Array.Empty<FaceTemplate>();
            var plain = _protector.Unprotect(File.ReadAllBytes(_path));
            return JsonSerializer.Deserialize<FaceTemplate[]>(plain, PipeProtocol.Json) ?? Array.Empty<FaceTemplate>();
        }
        catch (Exception e) when (e is JsonException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            return Array.Empty<FaceTemplate>();
        }
    }

    public void Save(IReadOnlyList<FaceTemplate> templates)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var data = _protector.Protect(JsonSerializer.SerializeToUtf8Bytes(templates, PipeProtocol.Json));
        var tmp = _path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, _path, overwrite: true);
    }

    public void Clear()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    /// <summary>Best cosine similarity of a probe against every stored embedding; -inf when nothing is enrolled.</summary>
    public static float BestScore(float[] probe, IReadOnlyList<FaceTemplate> templates)
    {
        float best = float.NegativeInfinity;
        foreach (var t in templates)
            foreach (var e in t.Embeddings)
                if (e.Length == probe.Length)
                    best = Math.Max(best, FaceMatcher.Cosine(probe, e));
        return best;
    }
}
