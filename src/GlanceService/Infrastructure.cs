using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using Glance.Core;

namespace Glance.Service;

static class Paths
{
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Glance");
    public static string Settings => Path.Combine(DataDir, "settings.json");
    public static string Faces => Path.Combine(DataDir, "faces.bin");
    public static string LogDir => Path.Combine(DataDir, "logs");
    public static string Models => Path.Combine(AppContext.BaseDirectory, "models");

    /// <summary>Creates %ProgramData%\Glance readable only by SYSTEM and Administrators.</summary>
    public static void EnsureDataDir()
    {
        var dir = Directory.CreateDirectory(DataDir);
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid })
            sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid, null), FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        dir.SetAccessControl(sec);
        Directory.CreateDirectory(LogDir);
    }
}

/// <summary>Tiny file log. Never pass secrets, embeddings or images.</summary>
static class Log
{
    static readonly object Gate = new();
    const long MaxBytes = 1024 * 1024;

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var path = Path.Combine(Paths.LogDir, "service.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                    File.Move(path, path + ".1", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

sealed class DpapiMachineProtector : ISecretProtector
{
    static readonly byte[] Entropy = "Glance.FaceTemplates.v1"u8.ToArray();
    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.LocalMachine);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine);
}
