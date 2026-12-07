using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IijmioMcp.Desktop;

internal static class CredentialStore
{
    private const string ApiKeyTarget = "IijmioMcp/openai/vision-api-key";
    private const string LoginTarget = "IijmioMcp/iijmio/login";
    private const uint GenericCredential = 1;
    private const uint PersistLocalMachine = 2;
    private const int NotFound = 1168;
    private const int MaxBlobBytes = 2560;

    public static string? ReadApiKey() => ReadString(ApiKeyTarget);

    public static string? ReadTunnelKey(string tunnelId) => ReadString(TunnelKeyTarget(tunnelId));

    public static void SaveTunnelKey(string tunnelId, string key) =>
        Write(TunnelKeyTarget(tunnelId), Encoding.Unicode.GetBytes(key), "OpenAI Secure MCP Tunnel");

    private static string TunnelKeyTarget(string tunnelId) => $"IijmioMcp/tunnel/{tunnelId}/runtime-key";

    private static string? ReadString(string target)
    {
        var blob = Read(target);
        if (blob is null)
            return null;
        try { return Encoding.Unicode.GetString(blob); }
        finally { CryptographicOperations.ZeroMemory(blob); }
    }

    public static void SaveApiKey(string key) => Write(ApiKeyTarget, Encoding.Unicode.GetBytes(key), "OpenAI");

    public static IijmioLogin? ReadLogin()
    {
        var blob = Read(LoginTarget);
        if (blob is null)
            return null;
        try
        {
            var login = JsonSerializer.Deserialize<IijmioLogin>(blob);
            if (login is null || string.IsNullOrWhiteSpace(login.Id) || string.IsNullOrEmpty(login.Password))
                throw new JsonException("Invalid saved IIJmio login.");
            return login;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
        }
    }

    public static void SaveLogin(IijmioLogin login) =>
        Write(LoginTarget, JsonSerializer.SerializeToUtf8Bytes(login), "IIJmio");

    private static byte[]? Read(string target)
    {
        if (!CredRead(target, GenericCredential, 0, out var entry))
        {
            var error = Marshal.GetLastWin32Error();
            return error == NotFound ? null : throw new Win32Exception(error);
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeCredential>(entry);
            if (credential.BlobSize == 0)
                return null;
            if (credential.BlobSize > MaxBlobBytes || credential.Blob == IntPtr.Zero)
                throw new InvalidOperationException("Invalid Windows credential blob.");
            var blob = new byte[credential.BlobSize];
            Marshal.Copy(credential.Blob, blob, 0, blob.Length);
            return blob;
        }
        finally
        {
            CredFree(entry);
        }
    }

    private static void Write(string target, byte[] blob, string displayName)
    {
        var secret = IntPtr.Zero;
        try
        {
            if (blob.Length is 0 or > MaxBlobBytes)
                throw new ArgumentException("Invalid Windows credential size.");
            secret = Marshal.AllocCoTaskMem(blob.Length);
            Marshal.Copy(blob, 0, secret, blob.Length);
            var credential = new NativeCredential
            {
                Type = GenericCredential,
                TargetName = target,
                BlobSize = checked((uint)blob.Length),
                Blob = secret,
                Persist = PersistLocalMachine,
                UserName = displayName
            };
            if (!CredWrite(ref credential, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
            if (secret != IntPtr.Zero)
            {
                Marshal.Copy(blob, 0, secret, blob.Length);
                Marshal.FreeCoTaskMem(secret);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref NativeCredential credential, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}

internal sealed class IijmioLogin(string id, string password)
{
    public string Id { get; } = id;
    public string Password { get; } = password;
}
