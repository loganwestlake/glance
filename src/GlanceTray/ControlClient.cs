using System;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Glance.Core;
using Microsoft.Win32;

namespace Glance.Tray;

/// <summary>Talks to GlanceService over the GlanceControl pipe. Returns null when the service can't be reached.</summary>
static class ControlClient
{
    public static async Task<Reply?> SendAsync(string type, object? body = null, int timeoutMs = 4000)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            await using var pipe = new NamedPipeClientStream(".", PipeNames.Control, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(Math.Min(timeoutMs, 2000), cts.Token);
            if (!ServerIsService(pipe)) return null; // never send the password to an impostor pipe
            var req = new Request(type, body is null ? null : PipeProtocol.ToElement(body));
            await PipeProtocol.WriteAsync(pipe, req, cts.Token);
            return await PipeProtocol.ReadAsync<Reply>(pipe, cts.Token);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Services run in session 0, which ordinary user programs can't start processes in. If GlanceService is
    /// stopped and another program creates a pipe with the same name, it fails this check.
    /// </summary>
    static bool ServerIsService(NamedPipeClientStream pipe)
    {
        return GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint pid)
            && ProcessIdToSessionId(pid, out uint session)
            && session == 0;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint processId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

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
        null => "Can't reach the Glance service. Try restarting your PC.",
        { Error: "NotOwner" } => "Only the person who set up Glance can change it.",
        { Error: { } e } => FriendlyText.ForReason(e),
        _ => "Something went wrong",
    };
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
