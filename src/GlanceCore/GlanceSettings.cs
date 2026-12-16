using System.Text.Json;

namespace Glance.Core;

public enum Strictness { Low, Standard, High }

public sealed record GlanceSettings
{
    public bool Enabled { get; init; } = true;
    public Strictness Strictness { get; init; } = Strictness.Standard;
    public bool RequireLiveness { get; init; } = true;
    /// <summary>Opt-in extra check that asks the user to turn their head. Off by default (needs no movement otherwise).</summary>
    public bool HeadTurnCheck { get; init; } = false;
    /// <summary>Anti-photo sensitivity: a frame at or above this (0..1) looks like a photo/screen. Lower = stricter.</summary>
    public double SpoofThreshold { get; init; } = 0.6;
    public bool AutoAttempt { get; init; } = true;
    public int AttemptTimeoutMs { get; init; } = 4000;
    public int CameraIndex { get; init; } = 0;

    public GlanceSettings Normalized() => this with
    {
        AttemptTimeoutMs = Math.Clamp(AttemptTimeoutMs, 1000, 15000),
        SpoofThreshold = Math.Clamp(SpoofThreshold <= 0 ? 0.6 : SpoofThreshold, 0.2, 0.95),
        CameraIndex = Math.Max(0, CameraIndex),
    };

    /// <summary>Missing or corrupt file gives defaults; never throws.</summary>
    public static GlanceSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new GlanceSettings();
            return (JsonSerializer.Deserialize<GlanceSettings>(File.ReadAllText(path), PipeProtocol.Json)
                    ?? new GlanceSettings()).Normalized();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new GlanceSettings();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Normalized(), PipeProtocol.Json));
        File.Move(tmp, path, overwrite: true);
    }
}
