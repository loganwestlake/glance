using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Glance.Core;
using Glance.Core.Auth;
using Microsoft.Extensions.Hosting;

namespace Glance.Service;

/// <summary>Hosts the GlanceAuth (lock screen) and GlanceControl (tray app) pipes.</summary>
sealed class GlanceWorker : BackgroundService
{
    readonly LsaCredentialVault _vault = new();
    readonly TemplateStore _store = new(Paths.Faces, new DpapiMachineProtector());
    readonly SemaphoreSlim _cameraLock = new(1, 1); // one attempt (and one FaceEngine user) at a time
    readonly Authenticator _auth;
    FaceEngine? _engine;

    public GlanceWorker()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        _auth = new Authenticator(
            () => GlanceSettings.Load(Paths.Settings),
            _store.Load,
            _vault,
            () => new OpenCvFaceSensor(_engine ??= new FaceEngine(Paths.Models)),
            () => clock.ElapsedMilliseconds,
            Log.Write);
    }

    protected override Task ExecuteAsync(CancellationToken ct)
    {
        Paths.EnsureDataDir();
        Log.Write("Glance service started.");
        // Load the face models now so the first unlock after boot isn't slowed down by it.
        _ = Task.Run(async () =>
        {
            await _cameraLock.WaitAsync(ct);
            try { _engine ??= new FaceEngine(Paths.Models); }
            catch (Exception e) { Log.Write($"Model load failed: {e.Message}"); }
            finally { _cameraLock.Release(); }
        }, ct);
        return Task.WhenAll(
            Serve(PipeNames.Auth, AuthPipeSecurity(), HandleAuthClient, ct),
            Serve(PipeNames.Control, ControlPipeSecurity(), HandleControlClient, ct));
    }

    // ---------- pipe plumbing ----------

    static PipeSecurity AuthPipeSecurity()
    {
        var sec = new PipeSecurity();
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return sec;
    }

    static PipeSecurity ControlPipeSecurity()
    {
        var sec = new PipeSecurity();
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        sec.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        return sec;
    }

    static async Task Serve(string name, PipeSecurity security, Func<NamedPipeServerStream, CancellationToken, Task> handler, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
                await pipe.WaitForConnectionAsync(ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e)
            {
                Log.Write($"Pipe {name} listen error: {e.Message}");
                await Task.Delay(1000, ct).ContinueWith(_ => { });
                continue;
            }

            _ = Task.Run(async () =>
            {
                await using (pipe)
                {
                    try { await handler(pipe, ct); }
                    catch (Exception e) when (e is IOException or InvalidDataException or JsonException or OperationCanceledException) { }
                    catch (Exception e) { Log.Write($"Pipe {name} client error: {e.GetType().Name}: {e.Message}"); }
                }
            }, ct);
        }
    }

    // ---------- lock screen ----------

    async Task HandleAuthClient(NamedPipeServerStream pipe, CancellationToken serviceCt)
    {
        var req = await PipeProtocol.ReadAsync<Request>(pipe, serviceCt);
        if (req.Type == AuthTypes.GetStatus)
        {
            var s = GlanceSettings.Load(Paths.Settings);
            bool ready = SafeIsReady();
            string? user = null;
            if (ready) { try { user = _vault.Load()?.User; } catch (Exception) { ready = false; } }
            await PipeProtocol.WriteAsync(pipe, AuthEvent.Info(ready, s.AutoAttempt, user), serviceCt);
            return;
        }
        if (req.Type != AuthTypes.Authenticate) return;
        bool requireAbsence = req.Body is { } b && b.Deserialize<AuthenticateBody>(PipeProtocol.Json)?.RequireAbsence == true;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(serviceCt);
        // The credential provider closes the pipe when the user picks another tile: cancel the attempt.
        _ = Task.Run(async () =>
        {
            try { await PipeProtocol.ReadAsync(pipe, cts.Token); } catch { }
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        });

        var result = await RunExclusive(cts.Token, requireAbsence, writeStatus: s =>
        {
            try { PipeProtocol.WriteAsync(pipe, AuthEvent.FromStatus(s), cts.Token).GetAwaiter().GetResult(); }
            catch { cts.Cancel(); }
        });
        Log.Write($"Lock screen attempt: {result.Reason}");
        await PipeProtocol.WriteAsync(pipe, AuthEvent.FromResult(result), cts.Token);
    }

    bool SafeIsReady()
    {
        try { return _auth.IsReady(); }
        catch (Exception e) { Log.Write($"Status error: {e.Message}"); return false; }
    }

    async Task<AuthResult> RunExclusive(CancellationToken ct, bool requireAbsence, Action<AuthStatus> writeStatus)
    {
        if (!await _cameraLock.WaitAsync(TimeSpan.FromSeconds(5), ct))
            return new AuthResult(false, AuthReasons.Error);
        try { return await _auth.AuthenticateAsync(null, writeStatus, ct, requireAbsence); }
        finally { _cameraLock.Release(); }
    }

    // ---------- tray app ----------

    async Task HandleControlClient(NamedPipeServerStream pipe, CancellationToken ct)
    {
        var req = await PipeProtocol.ReadAsync<Request>(pipe, ct);
        string clientName = "";
        bool clientIsAdmin = false;
        pipe.RunAsClient(() =>
        {
            using var id = WindowsIdentity.GetCurrent();
            clientName = id.Name; // MACHINE\user
            clientIsAdmin = new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        });

        Reply reply;
        try { reply = await HandleControl(req, clientName, clientIsAdmin, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Write($"Control {req.Type} failed: {e.GetType().Name}: {e.Message}");
            reply = new Reply(false, AuthReasons.Error);
        }
        await PipeProtocol.WriteAsync(pipe, reply, ct);
    }

    async Task<Reply> HandleControl(Request req, string client, bool isAdmin, CancellationToken ct)
    {
        var cred = _vault.Load();
        // Once set up, only the owner (or an elevated admin) may change Glance.
        bool mayChange = isAdmin || cred is null || string.Equals($"{cred.Domain}\\{cred.User}", client, StringComparison.OrdinalIgnoreCase);
        T Body<T>() => req.Body is { } b ? b.Deserialize<T>(PipeProtocol.Json) ?? throw new InvalidDataException() : throw new InvalidDataException();
        Reply Ok(object? body = null) => new(true, null, body is null ? null : PipeProtocol.ToElement(body));
        Reply Denied() => new(false, "NotOwner");

        switch (req.Type)
        {
            case ControlTypes.GetStatus:
                var s = GlanceSettings.Load(Paths.Settings);
                return Ok(new StatusInfo(s.Enabled, _store.Load().Select(t => t.Appearance).ToArray(), cred is not null, cred?.User));

            case ControlTypes.GetSettings:
                return Ok(GlanceSettings.Load(Paths.Settings));

            case ControlTypes.SetSettings:
                if (!mayChange) return Denied();
                Body<GlanceSettings>().Normalized().Save(Paths.Settings);
                return Ok();

            case ControlTypes.SaveTemplates:
            {
                if (!mayChange) return Denied();
                var body = Body<SaveTemplatesBody>();
                if (!body.IsValid()) return new Reply(false, "InvalidTemplates");
                var list = _store.Load().Where(t => t.Appearance != body.Appearance).ToList();
                list.Add(new FaceTemplate(body.Appearance, body.Embeddings));
                _store.Save(list.OrderBy(t => t.Appearance == Appearances.Default ? 0 : 1).ToList());
                Log.Write($"Saved appearance {body.Appearance} ({body.Embeddings.Length} embeddings).");
                return Ok();
            }

            case ControlTypes.Reset:
                if (!mayChange) return Denied();
                _store.Clear();
                _vault.Clear();
                Log.Write("Glance reset.");
                return Ok();

            case ControlTypes.SetPassword:
            {
                if (!mayChange) return Denied();
                var parts = client.Split('\\', 2);
                if (parts.Length != 2) return new Reply(false, AuthReasons.Error);
                var c = new StoredCredential(parts[1], parts[0], Body<SetPasswordBody>().Password);
                if (!_vault.Verify(c)) return new Reply(false, AuthReasons.PasswordWrong);
                _vault.Save(c);
                Log.Write("Password stored.");
                return Ok();
            }

            case ControlTypes.TestMatch:
            {
                var r = await RunExclusive(ct, false, _ => { });
                return Ok(new TestResult(r.Success, r.Reason)); // never return the password
            }

            default:
                return new Reply(false, "UnknownRequest");
        }
    }

    public override void Dispose()
    {
        _engine?.Dispose();
        _cameraLock.Dispose();
        base.Dispose();
    }
}
