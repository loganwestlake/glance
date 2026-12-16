using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Glance.Core;

/// <summary>Named pipe names shared by the service, tray app and credential provider.</summary>
public static class PipeNames
{
    /// <summary>SYSTEM-only pipe used by the lock screen credential provider.</summary>
    public const string Auth = "GlanceAuth";
    /// <summary>Pipe used by the tray app (interactive users + admins).</summary>
    public const string Control = "GlanceControl";
}

public static class AuthReasons
{
    public const string Ok = "Ok";
    public const string NoFace = "NoFace";
    public const string NotRecognized = "NotRecognized";
    public const string LivenessFailed = "LivenessFailed";
    public const string NoCamera = "NoCamera";
    public const string Disabled = "Disabled";
    public const string NotEnrolled = "NotEnrolled";
    public const string Timeout = "Timeout";
    public const string PasswordChanged = "PasswordChanged";
    public const string PasswordWrong = "PasswordWrong";
    /// <summary>The user's face never left the camera after locking, so Glance didn't unlock (see requireAbsence).</summary>
    public const string Present = "Present";
    /// <summary>The frame looked like a printed photo or a screen, not a real face.</summary>
    public const string PhotoDetected = "PhotoDetected";
    public const string Error = "Error";
}

public sealed record Request(string Type, JsonElement? Body);

/// <summary>Progress update streamed while an authentication attempt runs.</summary>
public sealed record AuthStatus(string State, string Message);

public sealed record AuthResult(bool Success, string Reason, string? User = null, string? Domain = null, string? Password = null);

/// <summary>Generic reply for control requests.</summary>
public sealed record Reply(bool Ok, string? Error = null, JsonElement? Body = null);

/// <summary>4-byte little-endian length prefix + UTF-8 JSON, max 256 KiB (enrollment uploads ~170 KB).</summary>
public static class PipeProtocol
{
    public const int MaxMessageBytes = 256 * 1024;

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken ct)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message, Json);
        if (payload.Length > MaxMessageBytes) throw new InvalidDataException("Message too large.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<JsonDocument> ReadAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[4];
        await ReadExactlyAsync(stream, header, ct).ConfigureAwait(false);
        int len = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (len < 0 || len > MaxMessageBytes) throw new InvalidDataException($"Bad message length {len}.");
        var payload = new byte[len];
        await ReadExactlyAsync(stream, payload, ct).ConfigureAwait(false);
        try { return JsonDocument.Parse(payload); }
        catch (JsonException e) { throw new InvalidDataException("Message is not valid JSON.", e); }
    }

    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken ct)
    {
        using var doc = await ReadAsync(stream, ct).ConfigureAwait(false);
        return doc.Deserialize<T>(Json) ?? throw new InvalidDataException("Empty message.");
    }

    public static JsonElement ToElement<T>(T value) => JsonSerializer.SerializeToElement(value, Json);

    private static async Task ReadExactlyAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        int read = 0;
        while (read < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0) throw new EndOfStreamException();
            read += n;
        }
    }
}
