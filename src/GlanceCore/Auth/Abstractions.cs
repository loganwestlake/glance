namespace Glance.Core.Auth;

/// <summary>One processed camera frame: the primary face (if any), its embedding, and how much it looks like
/// a photo/screen (0 real … 1 fake; NaN = not measured). FrameOk is false when the camera dropped the frame.</summary>
public sealed record FaceObservation(DetectedFace? Face, float[]? Embedding, bool FrameOk = true, float SpoofScore = float.NaN)
{
    public static readonly FaceObservation Dropped = new(null, null, false);
}

/// <summary>Body of an Authenticate request on the GlanceAuth pipe.</summary>
public sealed record AuthenticateBody(bool RequireAbsence);

/// <summary>Camera + face engine. Next() blocks for a frame; null means the camera stopped delivering.</summary>
public interface IFaceSensor : IDisposable
{
    bool TryOpen(int cameraIndex);
    FaceObservation? Next();
}

public sealed record StoredCredential(string User, string Domain, string Password);

/// <summary>Holds the Windows password. On Windows: LSA private data, verified with LogonUser.</summary>
public interface ICredentialVault
{
    StoredCredential? Load();
    void Save(StoredCredential credential);
    void Clear();
    bool Verify(StoredCredential credential);
}

/// <summary>Flat message on the GlanceAuth pipe, easy to parse from C++.</summary>
public sealed record AuthEvent(
    string Kind,
    string? State = null,
    string? Message = null,
    bool? Success = null,
    string? Reason = null,
    string? User = null,
    string? Domain = null,
    string? Password = null,
    bool? Ready = null,
    bool? AutoAttempt = null)
{
    public static AuthEvent FromStatus(AuthStatus s) => new("status", State: s.State, Message: s.Message);

    public static AuthEvent FromResult(AuthResult r) =>
        new("result", Success: r.Success, Reason: r.Reason, User: r.User, Domain: r.Domain, Password: r.Password);

    public static AuthEvent Info(bool ready, bool autoAttempt, string? user) => new("info", User: user, Ready: ready, AutoAttempt: autoAttempt);
}
