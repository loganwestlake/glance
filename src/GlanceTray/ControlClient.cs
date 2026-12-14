using System;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glance.Core;
using Microsoft.Win32;

namespace Glance.Tray;

/// <summary>Talks to GlanceService over the GlanceControl pipe. Returns null when the service can't be reached;
/// <see cref="LastProblem"/> then says why.</summary>
static class ControlClient
{
    /// <summary>Why the last call returned null (shown to the user and written to the tray log).</summary>
    public static string LastProblem { get; private set; } = "";

    public static async Task<Reply?> SendAsync(string type, object? body = null, int timeoutMs = 4000)
    {
        string stage = "connect";
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            await using var pipe = new NamedPipeClientStream(".", PipeNames.Control, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(Math.Min(timeoutMs, 2000), cts.Token);
            stage = "verify";
            if (!ServerIsService(pipe, out string why)) return Problem(type, $"untrusted: {why}"); // never send the password to an impostor
            stage = "send";
            var req = new Request(type, body is null ? null : PipeProtocol.ToElement(body));
            await PipeProtocol.WriteAsync(pipe, req, cts.Token);
            stage = "reply";
            var reply = await PipeProtocol.ReadAsync<Reply>(pipe, cts.Token);
            LastProblem = "";
            return reply;
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return Problem(type, $"{stage}: {e.GetType().Name}: {e.Message}");
        }
    }

    static Reply? Problem(string type, string detail)
    {
        LastProblem = detail;
        TrayLog.Write($"{type} failed at {detail}");
        return null;
    }

    /// <summary>
    /// Services run in session 0, which ordinary user programs can't start processes in. If GlanceService is
    /// stopped and another program creates a pipe with the same name, it fails this check.
    /// The session comes from the system process list, which any user may read (ProcessIdToSessionId needs
    /// PROCESS_QUERY_INFORMATION on the service, which a normal user doesn't get — that made every call fail).
    /// </summary>
    static bool ServerIsService(NamedPipeClientStream pipe, out string why)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid))
        {
            why = $"no server pid (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})";
            return false;
        }
        // OLD CHECK (kept for one commit to prove the end-to-end test catches it).
        bool okSession = ProcessIdToSessionId(pid, out uint session) && session == 0;
        why = $"pid {pid} ProcessIdToSessionId -> {okSession} (error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()})";
        return okSession;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint processId);

    public static async Task<StatusInfo?> GetStatusAsync()
    {
        var r = await SendAsync(ControlTypes.GetStatus);
        return r is { Ok: true, Body: { } b } ? b.Deserialize<StatusInfo>(PipeProtocol.Json) : null;
    }

    public static async Task<GlanceSettings?> GetSettingsAsync()
    {
        var r = await SendAsync(ControlTypes.GetSettings);
        return r is { Ok: true, Body: { } b } ? b.Deserialize<GlanceSettings>(PipeProtocol.Json) : null;
    }

    public static Task<Reply?> SetSettingsAsync(GlanceSettings s) => SendAsync(ControlTypes.SetSettings, s);

    public static Task<Reply?> SaveTemplatesAsync(SaveTemplatesBody body) => SendAsync(ControlTypes.SaveTemplates, body, 8000);

    public static Task<Reply?> SetPasswordAsync(string password) => SendAsync(ControlTypes.SetPassword, new SetPasswordBody(password), 8000);

    public static Task<Reply?> ResetAsync() => SendAsync(ControlTypes.Reset);

    public static async Task<TestResult?> TestAsync()
    {
        var r = await SendAsync(ControlTypes.TestMatch, null, 25000);
        return r is { Ok: true, Body: { } b } ? b.Deserialize<TestResult>(PipeProtocol.Json) : null;
    }

    public static string ErrorText(Reply? r) => r switch
    {
        null when LastProblem.StartsWith("connect") => "The Glance service isn't running. Restart your PC, or reinstall Glance.",
        null when LastProblem.StartsWith("untrusted") => "Glance couldn't confirm it's talking to its own service, so it stopped to keep your password safe.",
        null => "The Glance service didn't answer. Try again in a moment.",
        { Error: "NotOwner" } => "Only the person who set up Glance can change it.",
        { Error: { } e } => FriendlyText.ForReason(e),
        _ => "Something went wrong",
    };
}

/// <summary>Small per-user log for troubleshooting: %LOCALAPPDATA%\Glance\tray.log. Never passwords or images.</summary>
static class TrayLog
{
    public static string PathName => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Glance", "tray.log");

    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
            if (File.Exists(PathName) && new FileInfo(PathName).Length > 512 * 1024) File.Delete(PathName);
            File.AppendAllText(PathName, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Checks that the normal password sign-in is still available as a fallback.</summary>
static class SystemChecks
{
    const string PasswordProvider = "{60b78e88-ead8-445c-9cfd-0b87f74ea6cd}";

    public static bool PasswordSignInRestricted()
    {
        try
        {
            using var pl = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device");
            if (pl?.GetValue("DevicePasswordLessBuildVersion") is int v && v == 2) return true;
            using var pol = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\System");
            return pol?.GetValue("ExcludedCredentialProviders") is string ex
                && ex.Contains(PasswordProvider, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }
}

/// <summary>"Start Glance with Windows" via the per-user Run key.</summary>
static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string AppKey = @"Software\Glance";
    const string Name = "Glance";

    public static bool IsEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(Name) is string;
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>Turns startup on the first time Glance runs for this user; respects the user's later choice.</summary>
    public static void EnsureFirstRunDefault()
    {
        using var app = Registry.CurrentUser.CreateSubKey(AppKey);
        if (app.GetValue("StartupConfigured") is not null) return;
        Set(true);
        app.SetValue("StartupConfigured", 1);
    }
}
