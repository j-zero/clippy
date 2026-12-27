using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Clippy.App.Platform.Windows;

/// <summary>The key in a file only this Windows account can decrypt (DPAPI).</summary>
[SupportedOSPlatform("windows")]
public sealed class ProtectedKey(string file) : ISecretStore
{
    private static readonly byte[] Purpose = "Clippy-Verlauf"u8.ToArray();

    public async Task<byte[]?> ReadAsync()
    {
        if (!File.Exists(file)) return null;
        try { return ProtectedData.Unprotect(await File.ReadAllBytesAsync(file), Purpose, DataProtectionScope.CurrentUser); }
        catch (CryptographicException e) { throw new IOException("Der Schlüssel für den Verlauf gehört zu einem anderen Windows-Konto.", e); }
    }

    public Task WriteAsync(byte[] secret)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return File.WriteAllBytesAsync(file, ProtectedData.Protect(secret, Purpose, DataProtectionScope.CurrentUser));
    }

    public Task DeleteAsync() { File.Delete(file); return Task.CompletedTask; }
}
