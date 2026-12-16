namespace Glance.Core.Auth;

/// <summary>Runs one face unlock attempt: camera → match → passive liveness → optional head-turn → credential.</summary>
public sealed class Authenticator
{
    public const string MsgLooking = "Looking for you…";
    public const string MsgMove = "Move your head slightly";
    public const string MsgTurn = "Turn your head slightly left";
    public const string MsgUnlocking = "Unlocking…";

    const int AbsenceWarmupFrames = 10; // first frames are often dark while exposure settles
    const int AbsenceFrames = 8;        // ~0.3-0.5 s with no face counts as "the user left"
    const float ChallengeTurn = 0.25f;
    const float ChallengeReturn = 0.12f;

    readonly Func<GlanceSettings> _settings;
    readonly Func<IReadOnlyList<FaceTemplate>> _templates;
    readonly ICredentialVault _vault;
    readonly Func<IFaceSensor> _sensorFactory;
    readonly Func<long> _nowMs;
    readonly Action<string>? _log;
    readonly int _readTimeoutMs;
    StoredCredential? _staleCredential; // failed LogonUser once; don't feed it to the lockout counter again

    public Authenticator(Func<GlanceSettings> settings, Func<IReadOnlyList<FaceTemplate>> templates,
        ICredentialVault vault, Func<IFaceSensor> sensorFactory, Func<long> nowMs, Action<string>? log = null,
        int readTimeoutMs = 3000)
    {
        _readTimeoutMs = readTimeoutMs;
        _settings = settings;
        _templates = templates;
        _vault = vault;
        _sensorFactory = sensorFactory;
        _nowMs = nowMs;
        _log = log;
    }

    /// <summary>Ready = enabled, a face enrolled and a password stored.</summary>
    public bool IsReady() => _settings().Enabled && _templates().Count > 0 && _vault.Load() is not null;

    /// <param name="requireAbsenceFirst">Ignore faces until the camera has seen nobody for a moment. The lock screen
    /// sets this right after locking so that locking with your face in view doesn't unlock again straight away.</param>
    public Task<AuthResult> AuthenticateAsync(int? timeoutMs, Action<AuthStatus> onStatus, CancellationToken ct,
        bool requireAbsenceFirst = false) =>
        Task.Run(() => Authenticate(timeoutMs, onStatus, ct, requireAbsenceFirst));

    AuthResult Authenticate(int? timeoutMs, Action<AuthStatus> onStatus, CancellationToken ct, bool requireAbsenceFirst)
    {
        var settings = _settings().Normalized();
        if (!settings.Enabled) return Fail(AuthReasons.Disabled);
        var templates = _templates();
        var credential = _vault.Load();
        if (templates.Count == 0 || credential is null) return Fail(AuthReasons.NotEnrolled);
        if (credential == _staleCredential) return Fail(AuthReasons.PasswordChanged);

        string? lastMessage = null;
        void Status(string state, string msg)
        {
            if (msg == lastMessage) return;
            lastMessage = msg;
            onStatus(new AuthStatus(state, msg));
        }

        var sensor = _sensorFactory();
        Task<FaceObservation?>? stuckRead = null;
        try
        {
            if (!sensor.TryOpen(settings.CameraIndex)) return Fail(AuthReasons.NoCamera);
            Status("scan", MsgLooking);

            long deadline = _nowMs() + Math.Clamp(timeoutMs ?? settings.AttemptTimeoutMs, 1000, 15000);
            var scores = new List<float>();
            var liveness = new LivenessAnalyzer();
            bool sawFace = false, matched = false, live = false;
            bool headTurn = settings.HeadTurnCheck; // opt-in; most users unlock without moving
            var neutral = new List<float>();
            bool turned = false, challengeDone = !headTurn;
            bool absenceSeen = !requireAbsenceFirst, sawPresent = false;
            int goodFrames = 0, noFaceRun = 0;

            while (_nowMs() < deadline)
            {
                ct.ThrowIfCancellationRequested();
                // Camera drivers can block inside a read for many seconds: bound it.
                var read = Task.Run(sensor.Next);
                bool finished;
                try { finished = read.Wait(_readTimeoutMs, ct); }
                catch (OperationCanceledException) { stuckRead = read.IsCompleted ? null : read; throw; }
                if (!finished)
                {
                    stuckRead = read;
                    _log?.Invoke("Camera read timed out.");
                    return Fail(AuthReasons.NoCamera);
                }
                var obs = read.Result;
                if (obs is null) return Fail(AuthReasons.NoCamera);
                if (!obs.FrameOk) continue;
                goodFrames++;

                if (!absenceSeen)
                {
                    if (obs.Face is not null) { sawPresent = true; noFaceRun = 0; }
                    else if (goodFrames > AbsenceWarmupFrames && ++noFaceRun >= AbsenceFrames) absenceSeen = true;
                    continue;
                }

                if (obs.Face is null || obs.Embedding is null) continue;
                sawFace = true;

                scores.Add(TemplateStore.BestScore(obs.Embedding, templates));
                liveness.Add(obs.Face.Landmarks);
                matched = FaceMatcher.Decide(scores, settings.Strictness);
                live = !settings.RequireLiveness || liveness.IsLive;

                if (headTurn && !challengeDone)
                {
                    float yaw = FaceGeometry.EstimatePose(obs.Face.Landmarks).Yaw;
                    if (neutral.Count < 3) neutral.Add(yaw);
                    else
                    {
                        float d = MathF.Abs(yaw - neutral.Average());
                        if (d >= ChallengeTurn) turned = true;
                        else if (turned && d <= ChallengeReturn) challengeDone = true;
                    }
                }

                if (!matched) continue;
                if (!live) { Status("move", MsgMove); continue; }
                if (!challengeDone) { Status("turn", MsgTurn); continue; }

                Status("unlock", MsgUnlocking);
                if (!_vault.Verify(credential))
                {
                    _staleCredential = credential;
                    return Fail(AuthReasons.PasswordChanged);
                }
                return new AuthResult(true, AuthReasons.Ok, credential.User, credential.Domain, credential.Password);
            }

            if (!absenceSeen && sawPresent) return Fail(AuthReasons.Present);
            if (!sawFace) return Fail(AuthReasons.NoFace);
            if (matched) return Fail(AuthReasons.LivenessFailed);
            return Fail(AuthReasons.NotRecognized);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            _log?.Invoke($"Authentication error: {e.GetType().Name}: {e.Message}");
            return Fail(AuthReasons.Error);
        }
        finally
        {
            // Never dispose the camera while a read is still running inside it.
            if (stuckRead is null) sensor.Dispose();
            else stuckRead.ContinueWith(_ => sensor.Dispose(), TaskScheduler.Default);
        }
    }

    static AuthResult Fail(string reason) => new(false, reason);
}
