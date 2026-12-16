namespace Glance.Core;

/// <summary>
/// Drives one setup pass: calibrates a neutral head pose, lights ring ticks as the head circles
/// (in mirrored, selfie-view coordinates), and keeps a spread of embeddings across head directions.
/// </summary>
public sealed class EnrollmentTracker
{
    public const int TickCount = 60;
    public const int CompleteTicks = 56;
    public const int NeutralFrames = 8;
    public const int MaxEmbeddings = 20;
    const int Sectors = 15;          // one embedding per 4-tick sector
    const int Spread = 2;            // ticks lit on each side of the pointed one
    const float Gain = 2.5f;         // raw pose offsets are small; scale them up before the dead zone
    const float DeadZone = 0.15f;
    const float Smoothing = 0.4f;    // weight of the newest frame; steadies the pose of small, distant faces

    readonly bool[] _lit = new bool[TickCount];
    readonly bool[] _sampled = new bool[Sectors];
    readonly List<float[]> _embeddings = new();
    float _nYaw, _nPitch;
    float _sYaw, _sPitch;
    int _neutralSeen;

    public IReadOnlyList<bool> Lit => _lit;
    public int LitCount { get; private set; }
    public bool IsCalibrated => _neutralSeen >= NeutralFrames;
    public bool IsComplete => LitCount >= CompleteTicks;
    public IReadOnlyList<float[]> Embeddings => _embeddings;

    /// <summary>Feeds one frame's landmarks. <paramref name="embed"/> is called only when a sample is wanted.
    /// Returns the ticks newly lit by this frame.</summary>
    public IReadOnlyList<int> Add(Landmarks l, Func<float[]> embed)
    {
        var (yaw, pitch) = FaceGeometry.EstimatePose(l);
        if (!IsCalibrated)
        {
            _nYaw += yaw;
            _nPitch += pitch;
            _neutralSeen++;
            if (_neutralSeen is 3 or NeutralFrames) _embeddings.Add(embed());
            if (IsCalibrated)
            {
                _nYaw /= NeutralFrames;
                _nPitch /= NeutralFrames;
                _sYaw = _nYaw;
                _sPitch = _nPitch;
            }
            return Array.Empty<int>();
        }

        _sYaw += (yaw - _sYaw) * Smoothing;
        _sPitch += (pitch - _sPitch) * Smoothing;
        // Mirror yaw so the ring matches the selfie preview.
        int? tick = FaceGeometry.TickForPose(-(_sYaw - _nYaw) * Gain, (_sPitch - _nPitch) * Gain, TickCount, DeadZone);
        if (tick is not int t) return Array.Empty<int>();

        var newly = new List<int>();
        for (int d = -Spread; d <= Spread; d++)
        {
            int i = ((t + d) % TickCount + TickCount) % TickCount;
            if (_lit[i]) continue;
            _lit[i] = true;
            LitCount++;
            newly.Add(i);
        }

        int sector = t * Sectors / TickCount;
        if (!_sampled[sector] && _embeddings.Count < MaxEmbeddings)
        {
            _sampled[sector] = true;
            _embeddings.Add(embed());
        }
        return newly;
    }
}

/// <summary>Short user-facing text for service result codes.</summary>
public static class FriendlyText
{
    public static string ForReason(string reason) => reason switch
    {
        AuthReasons.Ok => "Recognized",
        AuthReasons.NoFace => "No face found",
        AuthReasons.NotRecognized => "Face not recognized",
        AuthReasons.LivenessFailed => "Move your head slightly and try again",
        AuthReasons.NoCamera => "Camera unavailable",
        AuthReasons.Disabled => "Glance is turned off",
        AuthReasons.NotEnrolled => "Glance isn't set up yet",
        AuthReasons.Timeout => "Took too long — try again",
        AuthReasons.PasswordChanged => "Your password changed — open Glance to update it",
        AuthReasons.PasswordWrong => "That password didn't work",
        AuthReasons.PhotoDetected => "That looked like a photo, not a real face",
        _ => "Something went wrong",
    };
}
