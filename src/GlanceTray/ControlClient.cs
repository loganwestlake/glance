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
            var req = new Request(type, body is null ? null : PipeProtocol.ToElement(body));
            await PipeProtocol.WriteAsync(pipe, req, cts.Token);
            return await PipeProtocol.ReadAsync<Reply>(pipe, cts.Token);
        }
        catch (Exception e) when (e is IOException or TimeoutException or OperationCanceledException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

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
