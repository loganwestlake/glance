namespace Glance.Core;

/// <summary>Request types on the GlanceControl pipe (tray app → service).</summary>
public static class ControlTypes
{
    public const string GetStatus = "GetStatus";
    public const string GetSettings = "GetSettings";
    public const string SetSettings = "SetSettings";
    public const string SaveTemplates = "SaveTemplates";
    public const string Reset = "Reset";
    public const string SetPassword = "SetPassword";
    public const string TestMatch = "TestMatch";
}

/// <summary>Request types on the GlanceAuth pipe (credential provider → service).</summary>
public static class AuthTypes
{
    public const string GetStatus = "GetStatus";
    public const string Authenticate = "Authenticate";
}

public static class Appearances
{
    public const string Default = "Default";
    public const string Alternate = "Alternate";
    public static bool IsValid(string name) => name is Default or Alternate;
}

public sealed record StatusInfo(bool Enabled, string[] Appearances, bool PasswordSet, string? User);

public sealed record SaveTemplatesBody(string Appearance, float[][] Embeddings)
{
    public const int EmbeddingLength = 128;
    public const int MaxEmbeddings = 100;

    public bool IsValid() =>
        Appearances.IsValid(Appearance)
        && Embeddings is { Length: > 0 and <= MaxEmbeddings }
        && Embeddings.All(e => e is { Length: EmbeddingLength } && e.All(float.IsFinite));
}

public sealed record SetPasswordBody(string Password);

public sealed record TestResult(bool Success, string Reason);
