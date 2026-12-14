using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using Glance.Core;
using Glance.Core.Auth;

namespace Glance.Service;

/// <summary>
/// Stores the Windows credential as an LSA local secret (L$ prefix): only SYSTEM (and administrators, who can
/// become SYSTEM anyway) can read it, and it never leaves the machine.
/// </summary>
sealed class LsaCredentialVault : ICredentialVault
{
    const string KeyName = "L$GlanceCredential";
    const uint POLICY_ALL_ACCESS = 0x000F0FFF;
    const uint STATUS_OBJECT_NAME_NOT_FOUND = 0xC0000034;
    const int LOGON32_LOGON_NETWORK = 3;
    const int LOGON32_PROVIDER_DEFAULT = 0;

    public StoredCredential? Load()
    {
        using var policy = Policy.Open();
        using var key = new LsaString(KeyName);
        var keyStr = key.Value;
        uint status = LsaRetrievePrivateData(policy.Handle, ref keyStr, out var data);
        if (status == STATUS_OBJECT_NAME_NOT_FOUND) return null;
        Check(status);
        try
        {
            if (data == IntPtr.Zero) return null;
            var s = Marshal.PtrToStructure<LSA_UNICODE_STRING>(data);
            if (s.Length == 0) return null;
            var json = Marshal.PtrToStringUni(s.Buffer, s.Length / 2);
            return JsonSerializer.Deserialize<StoredCredential>(json, PipeProtocol.Json);
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            if (data != IntPtr.Zero) LsaFreeMemory(data);
        }
    }

    public void Save(StoredCredential credential)
    {
        using var policy = Policy.Open();
        using var key = new LsaString(KeyName);
        using var value = new LsaString(JsonSerializer.Serialize(credential, PipeProtocol.Json));
        var keyStr = key.Value;
        var valueStr = value.Value;
        IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf<LSA_UNICODE_STRING>());
        try
        {
            Marshal.StructureToPtr(valueStr, p, false);
            Check(LsaStorePrivateData(policy.Handle, ref keyStr, p));
        }
        finally
        {
            Marshal.FreeHGlobal(p);
        }
    }

    public void Clear()
    {
        using var policy = Policy.Open();
        using var key = new LsaString(KeyName);
        var keyStr = key.Value;
        uint status = LsaStorePrivateData(policy.Handle, ref keyStr, IntPtr.Zero);
        if (status != STATUS_OBJECT_NAME_NOT_FOUND) Check(status);
    }

    const int ERROR_LOGON_FAILURE = 1326;

    /// <summary>
    /// Checks the password without starting a session. A wrong password counts toward account lockout.
    /// Only "unknown user name or bad password" means wrong: other failures (account locked, network logon
    /// not allowed by policy…) are left for the real sign-in to report.
    /// </summary>
    public bool Verify(StoredCredential c)
    {
        if (LogonUserW(c.User, c.Domain, c.Password, LOGON32_LOGON_NETWORK, LOGON32_PROVIDER_DEFAULT, out var token))
        {
            CloseHandle(token);
            return true;
        }
        int err = Marshal.GetLastWin32Error();
        if (err != ERROR_LOGON_FAILURE) Log.Write($"Password check inconclusive (error {err}); letting sign-in decide.");
        return err != ERROR_LOGON_FAILURE;
    }

    static void Check(uint ntStatus)
    {
        if (ntStatus != 0) throw new Win32Exception((int)LsaNtStatusToWinError(ntStatus));
    }

    sealed class Policy : IDisposable
    {
        public IntPtr Handle { get; private init; }

        public static Policy Open()
        {
            var attrs = new LSA_OBJECT_ATTRIBUTES { Length = Marshal.SizeOf<LSA_OBJECT_ATTRIBUTES>() };
            Check(LsaOpenPolicy(IntPtr.Zero, ref attrs, POLICY_ALL_ACCESS, out var h));
            return new Policy { Handle = h };
        }

        public void Dispose() => LsaClose(Handle);
    }

    /// <summary>LSA_UNICODE_STRING over unmanaged memory that is zeroed on dispose.</summary>
    sealed class LsaString : IDisposable
    {
        public LSA_UNICODE_STRING Value;
        readonly int _bytes;

        public LsaString(string s)
        {
            _bytes = s.Length * 2;
            Value.Buffer = Marshal.StringToHGlobalUni(s);
            Value.Length = (ushort)_bytes;
            Value.MaximumLength = (ushort)(_bytes + 2);
        }

        public void Dispose()
        {
            unsafe { new Span<byte>((void*)Value.Buffer, _bytes).Clear(); }
            Marshal.FreeHGlobal(Value.Buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LSA_UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LSA_OBJECT_ATTRIBUTES
    {
        public int Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [DllImport("advapi32.dll")] static extern uint LsaOpenPolicy(IntPtr systemName, ref LSA_OBJECT_ATTRIBUTES attrs, uint access, out IntPtr handle);
    [DllImport("advapi32.dll")] static extern uint LsaStorePrivateData(IntPtr policy, ref LSA_UNICODE_STRING key, IntPtr data);
    [DllImport("advapi32.dll")] static extern uint LsaRetrievePrivateData(IntPtr policy, ref LSA_UNICODE_STRING key, out IntPtr data);
    [DllImport("advapi32.dll")] static extern uint LsaFreeMemory(IntPtr buffer);
    [DllImport("advapi32.dll")] static extern uint LsaClose(IntPtr handle);
    [DllImport("advapi32.dll")] static extern uint LsaNtStatusToWinError(uint status);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool LogonUserW(string user, string domain, string password, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
}
