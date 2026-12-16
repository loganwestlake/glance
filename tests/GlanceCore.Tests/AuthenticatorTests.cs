using System.Drawing;
using Glance.Core;
using Glance.Core.Auth;

namespace GlanceCore.Tests;

sealed class FakeClock
{
    public long Now;
}

sealed class FakeSensor : IFaceSensor
{
    readonly FakeClock _clock;
    readonly Func<int, FaceObservation?> _frames;
    int _i;
    public bool CanOpen = true;
    public bool Opened, Disposed;

    public FakeSensor(FakeClock clock, Func<int, FaceObservation?> frames)
    {
        _clock = clock;
        _frames = frames;
    }

    public bool TryOpen(int cameraIndex) => Opened = CanOpen;

    public FaceObservation? Next()
    {
        _clock.Now += 33;
        return _frames(_i++);
    }

    public void Dispose() => Disposed = true;
}

sealed class FakeVault : ICredentialVault
{
    public StoredCredential? Stored = new("logan", "LAPTOP", "pw");
    public bool Valid = true;
    public int VerifyCalls;
    public StoredCredential? Load() => Stored;
    public void Save(StoredCredential c) => Stored = c;
    public void Clear() => Stored = null;
    public bool Verify(StoredCredential c) { VerifyCalls++; return Valid; }
}

public class AuthenticatorTests
{
    static readonly float[] Me = { 1f, 0f, 0f };
    static readonly float[] Stranger = { 0f, 1f, 0f };
    static readonly FaceTemplate[] Enrolled = { new("Default", new[] { Me }) };

    // Real-looking 3D head landmarks for a given yaw (see GeometryTests for the model).
    static Landmarks Head(float yawDeg)
    {
        double y = yawDeg * Math.PI / 180;
        (float, float, float)[] m = { (-0.5f, 0, 0), (0.5f, 0, 0), (0, 0.45f, -0.5f), (-0.4f, 0.9f, 0), (0.4f, 0.9f, 0) };
        var p = m.Select(v =>
        {
            double x1 = v.Item1 * Math.Cos(y) + v.Item3 * Math.Sin(y);
            double z1 = -v.Item1 * Math.Sin(y) + v.Item3 * Math.Cos(y);
            double d = 6 + z1;
            return new PointF((float)(320 + 600 * x1 / d), (float)(240 + 600 * v.Item2 / d));
        }).ToArray();
        return new Landmarks(p[0], p[1], p[2], p[3], p[4]);
    }

    static FaceObservation Obs(float[] emb, float yaw, float spoof = float.NaN) =>
        new(new DetectedFace(new RectangleF(200, 100, 200, 200), Head(yaw), 0.95f), emb, SpoofScore: spoof);

    static readonly float[] Wobble = { 0, 3, 6, 9, 6, 3, 0, -3, -6, -9 };
    static FaceObservation MovingMe(int i) => Obs(Me, Wobble[i % Wobble.Length]);
    // A photo of me: recognised as me, but every frame scores as fake (0.8).
    static FaceObservation PhotoOfMe(int i) => Obs(Me, Wobble[i % Wobble.Length], spoof: 0.8f);
    static FaceObservation RealMe(int i) => Obs(Me, Wobble[i % Wobble.Length], spoof: 0.05f);

    static (Authenticator auth, FakeSensor sensor, FakeVault vault, List<AuthStatus> statuses) Make(
        Func<int, FaceObservation?> frames, GlanceSettings? settings = null, IReadOnlyList<FaceTemplate>? templates = null)
    {
        var clock = new FakeClock();
        var sensor = new FakeSensor(clock, frames);
        var vault = new FakeVault();
        var s = settings ?? new GlanceSettings();
        var auth = new Authenticator(() => s, () => templates ?? Enrolled, vault, () => sensor, () => clock.Now);
        return (auth, sensor, vault, new List<AuthStatus>());
    }

    static Task<AuthResult> Run(Authenticator a, List<AuthStatus> st) => a.AuthenticateAsync(null, st.Add, default);

    [Fact]
    public async Task Authenticate_MovingEnrolledFace_ReturnsOkWithCredential()
    {
        var (auth, sensor, _, st) = Make(MovingMe);
        var r = await Run(auth, st);
        Assert.True(r.Success);
        Assert.Equal(AuthReasons.Ok, r.Reason);
        Assert.Equal("logan", r.User);
        Assert.Equal("LAPTOP", r.Domain);
        Assert.Equal("pw", r.Password);
        Assert.True(sensor.Disposed);
        Assert.Contains(st, s => s.Message == "Looking for you…");
    }

    [Fact]
    public async Task Authenticate_NoCamera_ReturnsNoCamera()
    {
        var (auth, sensor, _, st) = Make(MovingMe);
        sensor.CanOpen = false;
        var r = await Run(auth, st);
        Assert.False(r.Success);
        Assert.Equal(AuthReasons.NoCamera, r.Reason);
        Assert.Null(r.Password);
    }

    [Fact]
    public async Task Authenticate_CameraStopsDelivering_ReturnsNoCamera()
    {
        var (auth, _, _, st) = Make(_ => null);
        Assert.Equal(AuthReasons.NoCamera, (await Run(auth, st)).Reason);
    }

    [Fact]
    public async Task Authenticate_Disabled_ReturnsDisabled()
    {
        var (auth, sensor, _, st) = Make(MovingMe, new GlanceSettings { Enabled = false });
        Assert.Equal(AuthReasons.Disabled, (await Run(auth, st)).Reason);
        Assert.False(sensor.Opened);
    }

    [Fact]
    public async Task Authenticate_NoTemplates_ReturnsNotEnrolled()
    {
        var (auth, _, _, st) = Make(MovingMe, templates: Array.Empty<FaceTemplate>());
        Assert.Equal(AuthReasons.NotEnrolled, (await Run(auth, st)).Reason);
    }

    [Fact]
    public async Task Authenticate_NoPasswordStored_ReturnsNotEnrolled()
    {
        var (auth, _, vault, st) = Make(MovingMe);
        vault.Stored = null;
        Assert.Equal(AuthReasons.NotEnrolled, (await Run(auth, st)).Reason);
    }

    [Fact]
    public async Task Authenticate_StillPhotoOfMe_IsRejectedByAntiPhoto()
    {
        // A motionless photo is now caught by how it looks (anti-photo score), not by requiring movement.
        var (auth, _, _, st) = Make(_ => Obs(Me, 0, spoof: 0.85f));
        var r = await Run(auth, st);
        Assert.Equal(AuthReasons.PhotoDetected, r.Reason);
        Assert.Null(r.Password);
    }

    [Fact]
    public async Task Authenticate_StillRealFace_Unlocks()
    {
        // A motionless real face must unlock — we never force the user to move.
        var (auth, _, _, st) = Make(_ => Obs(Me, 0, spoof: 0.05f));
        Assert.True((await Run(auth, st)).Success);
    }

    [Fact]
    public async Task Authenticate_StillPhoto_AntiPhotoOff_ReturnsOk()
    {
        var (auth, _, _, st) = Make(_ => Obs(Me, 0, spoof: 0.9f), new GlanceSettings { RequireLiveness = false });
        Assert.True((await Run(auth, st)).Success);
    }

    [Fact]
    public async Task Authenticate_Stranger_ReturnsNotRecognized()
    {
        var (auth, _, _, st) = Make(i => Obs(Stranger, Wobble[i % Wobble.Length]));
        Assert.Equal(AuthReasons.NotRecognized, (await Run(auth, st)).Reason);
    }

    [Fact]
    public async Task Authenticate_NoFaceInView_ReturnsNoFace()
    {
        var (auth, _, _, st) = Make(_ => new FaceObservation(null, null));
        Assert.Equal(AuthReasons.NoFace, (await Run(auth, st)).Reason);
    }

    [Fact]
    public async Task Authenticate_RespectsTimeout()
    {
        int frames = 0;
        var (auth, _, _, st) = Make(_ => { frames++; return new FaceObservation(null, null); },
            new GlanceSettings { AttemptTimeoutMs = 2000 });
        Assert.Equal(AuthReasons.NoFace, (await Run(auth, st)).Reason);
        Assert.InRange(frames, 2000 / 33 - 1, 2000 / 33 + 1); // fake clock advances 33 ms per frame
    }

    [Fact]
    public async Task VerifyStoredCredential_Invalid_ReturnsPasswordChanged()
    {
        var (auth, _, vault, st) = Make(MovingMe);
        vault.Valid = false;
        var r = await Run(auth, st);
        Assert.False(r.Success);
        Assert.Equal(AuthReasons.PasswordChanged, r.Reason);
        Assert.Null(r.Password);
    }

    [Fact]
    public async Task StalePassword_IsNotRecheckedUntilChanged()
    {
        // Every failed check counts toward Windows' account lockout, so a known-stale password is not retried.
        var (auth, _, vault, st) = Make(MovingMe);
        vault.Valid = false;
        Assert.Equal(AuthReasons.PasswordChanged, (await Run(auth, st)).Reason);
        Assert.Equal(AuthReasons.PasswordChanged, (await Run(auth, st)).Reason);
        Assert.Equal(AuthReasons.PasswordChanged, (await Run(auth, st)).Reason);
        Assert.Equal(1, vault.VerifyCalls);

        vault.Stored = new StoredCredential("logan", "LAPTOP", "new-pw");
        vault.Valid = true;
        Assert.True((await Run(auth, st)).Success);
        Assert.Equal(2, vault.VerifyCalls);
    }

    [Fact]
    public async Task CameraReadHangs_ReturnsNoCamera_AndDisposesLater()
    {
        using var gate = new ManualResetEventSlim(false);
        var clock = new FakeClock();
        var sensor = new FakeSensor(clock, _ => { gate.Wait(); return null; });
        var s = new GlanceSettings();
        var auth = new Authenticator(() => s, () => Enrolled, new FakeVault(), () => sensor, () => clock.Now, readTimeoutMs: 200);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var r = await auth.AuthenticateAsync(null, _ => { }, default);
        Assert.Equal(AuthReasons.NoCamera, r.Reason);
        Assert.True(watch.ElapsedMilliseconds < 2000);
        Assert.False(sensor.Disposed); // never dispose a camera while a read is still inside it
        gate.Set();
        for (int i = 0; i < 50 && !sensor.Disposed; i++) await Task.Delay(20);
        Assert.True(sensor.Disposed);
    }

    [Fact]
    public async Task CancelDuringRead_DoesNotDisposeCameraMidRead()
    {
        using var gate = new ManualResetEventSlim(false);
        var clock = new FakeClock();
        var sensor = new FakeSensor(clock, _ => { gate.Wait(); return new FaceObservation(null, null); });
        var s = new GlanceSettings();
        var auth = new Authenticator(() => s, () => Enrolled, new FakeVault(), () => sensor, () => clock.Now, readTimeoutMs: 5000);
        using var cts = new CancellationTokenSource(150);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => auth.AuthenticateAsync(null, _ => { }, cts.Token));
        Assert.False(sensor.Disposed);
        gate.Set();
        for (int i = 0; i < 50 && !sensor.Disposed; i++) await Task.Delay(20);
        Assert.True(sensor.Disposed);
    }

    // Right after Win+L the user is usually still in front of the camera; the lock screen asks the service to
    // wait until the face has left before it may unlock, so locking doesn't immediately unlock again.
    static Task<AuthResult> RunAbsence(Authenticator a, List<AuthStatus> st) => a.AuthenticateAsync(null, st.Add, default, requireAbsenceFirst: true);

    [Fact]
    public async Task RequireAbsence_FaceNeverLeaves_ReturnsPresent()
    {
        var (auth, _, vault, st) = Make(MovingMe);
        var r = await RunAbsence(auth, st);
        Assert.False(r.Success);
        Assert.Equal(AuthReasons.Present, r.Reason);
        Assert.Equal(0, vault.VerifyCalls);
    }

    [Fact]
    public async Task RequireAbsence_FaceLeavesThenReturns_ReturnsOk()
    {
        var (auth, _, _, st) = Make(i => i < 15 ? MovingMe(i) : i < 30 ? new FaceObservation(null, null) : MovingMe(i));
        Assert.True((await RunAbsence(auth, st)).Success);
    }

    [Fact]
    public async Task RequireAbsence_DroppedFramesDoNotCountAsAbsence()
    {
        var (auth, _, _, st) = Make(i => i % 2 == 0 ? FaceObservation.Dropped : MovingMe(i));
        Assert.Equal(AuthReasons.Present, (await RunAbsence(auth, st)).Reason);
    }

    [Fact]
    public async Task RequireAbsence_DarkFirstFramesDoNotCountAsAbsence()
    {
        // Cameras often deliver a few dark frames while exposure settles; those must not count as "user left".
        var (auth, _, _, st) = Make(i => i < 8 ? new FaceObservation(null, null) : MovingMe(i));
        Assert.Equal(AuthReasons.Present, (await RunAbsence(auth, st)).Reason);
    }

    [Fact]
    public async Task PhotoOfMe_IsRejected_NoMovementNeeded()
    {
        var (auth, _, vault, st) = Make(PhotoOfMe); // default settings: anti-photo on, no head turn
        var r = await Run(auth, st);
        Assert.False(r.Success);
        Assert.Equal(AuthReasons.PhotoDetected, r.Reason);
        Assert.Equal(0, vault.VerifyCalls); // never even reaches the password
        Assert.Contains(st, s => s.Message == "Checking it's really you…");
    }

    [Fact]
    public async Task RealFace_PassesAntiPhoto_UnlocksWithoutMoving()
    {
        var (auth, _, _, st) = Make(RealMe);
        Assert.True((await Run(auth, st)).Success);
    }

    [Fact]
    public async Task AntiPhotoOff_PhotoUnlocks()
    {
        var (auth, _, _, st) = Make(PhotoOfMe, new GlanceSettings { RequireLiveness = false });
        Assert.True((await Run(auth, st)).Success);
    }

    [Fact]
    public async Task StricterSpoofThreshold_RejectsBorderlineFrame()
    {
        var borderline = (Func<int, FaceObservation?>)(i => Obs(Me, Wobble[i % Wobble.Length], spoof: 0.5f));
        Assert.True((await Run(Make(borderline).auth, new List<AuthStatus>())).Success);          // lenient default (0.6)
        var strict = Make(borderline, new GlanceSettings { SpoofThreshold = 0.4 });
        Assert.Equal(AuthReasons.PhotoDetected, (await Run(strict.auth, strict.statuses)).Reason); // stricter
    }

    [Fact]
    public async Task High_UnlocksWithoutMoving()
    {
        // Strict matching must not force any head movement: a tiny wobble still unlocks.
        var (auth, _, _, st) = Make(MovingMe, new GlanceSettings { Strictness = Strictness.High });
        Assert.True((await Run(auth, st)).Success);
        Assert.DoesNotContain(st, s => s.Message == "Turn your head slightly left");
    }

    [Fact]
    public async Task HeadTurnCheck_Off_ByDefault()
    {
        Assert.False(new GlanceSettings().HeadTurnCheck);
    }

    [Fact]
    public async Task HeadTurnCheck_On_RequiresTurn()
    {
        // Only when the user opts in: a small wobble never turns far enough.
        var (auth, _, _, st) = Make(MovingMe, new GlanceSettings { HeadTurnCheck = true });
        var r = await Run(auth, st);
        Assert.False(r.Success);
        Assert.Contains(st, s => s.Message == "Turn your head slightly left");
    }

    [Fact]
    public async Task HeadTurnCheck_On_TurnAndReturn_ReturnsOk()
    {
        float[] turn = { 0, 0, 0, 0, 0, 5, 10, 20, 30, 35, 30, 20, 10, 5, 0, 0, 0, 0 };
        var (auth, _, _, st) = Make(i => Obs(Me, turn[Math.Min(i, turn.Length - 1)]),
            new GlanceSettings { HeadTurnCheck = true });
        Assert.True((await Run(auth, st)).Success);
    }

    [Fact]
    public async Task Cancellation_StopsAndDisposesSensor()
    {
        var (auth, sensor, _, st) = Make(_ => new FaceObservation(null, null), new GlanceSettings { AttemptTimeoutMs = 15000 });
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => auth.AuthenticateAsync(null, st.Add, cts.Token));
        Assert.True(sensor.Disposed);
    }

    [Fact]
    public async Task SensorThrows_ReturnsError()
    {
        var (auth, _, _, st) = Make(_ => throw new InvalidOperationException("boom"));
        Assert.Equal(AuthReasons.Error, (await Run(auth, st)).Reason);
    }

    [Fact]
    public void AuthEvent_Info_IncludesUser()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(AuthEvent.Info(true, false, "logan"), PipeProtocol.Json);
        Assert.Equal("{\"kind\":\"info\",\"user\":\"logan\",\"ready\":true,\"autoAttempt\":false}", json);
    }

    [Fact]
    public void AuthEvent_SerializesFlat()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(AuthEvent.FromResult(new AuthResult(true, "Ok", "u", "d", "p\"w")), PipeProtocol.Json);
        Assert.Equal("{\"kind\":\"result\",\"success\":true,\"reason\":\"Ok\",\"user\":\"u\",\"domain\":\"d\",\"password\":\"p\\u0022w\"}", json);
        var st = System.Text.Json.JsonSerializer.Serialize(AuthEvent.FromStatus(new AuthStatus("scan", "Looking for you…")), PipeProtocol.Json);
        Assert.Equal("{\"kind\":\"status\",\"state\":\"scan\",\"message\":\"Looking for you\\u2026\"}", st);
    }
}
