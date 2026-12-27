using System.Security.Cryptography;
using System.Text.Json;

namespace Clippy.App;

/// <summary>Keeps one key in the password store of the desktop.</summary>
public interface ISecretStore
{
    /// <summary>Returns null if nothing is stored yet.</summary>
    Task<byte[]?> ReadAsync();
    Task WriteAsync(byte[] secret);
    Task DeleteAsync();
}

/// <summary>Saves the history encrypted (AES-GCM). The key never lies next to the file.</summary>
public sealed class HistoryStore(string file, ISecretStore secrets)
{
    public sealed record Content(IReadOnlyList<HistoryEntry> Pinned, IReadOnlyList<HistoryEntry> Recent);

    /// <summary>Screenshots add up; the oldest images that are not pinned are left out beyond this size.</summary>
    internal const long MaxImageBytes = 64L * 1024 * 1024;
    private const int KeySize = 32, NonceSize = 12, TagSize = 16;
    private static readonly byte[] Header = "CLIPPYH1"u8.ToArray();
    private readonly Lock _lock = new();
    private byte[]? _key;

    /// <summary>Fetches or creates the key and reads what is there. Until this succeeded nothing is written.</summary>
    /// <exception cref="IOException">The file exists, but cannot be decrypted at the moment. It is left untouched.</exception>
    public async Task<Content?> OpenAsync()
    {
        var key = await secrets.ReadAsync();
        if (key is not { Length: KeySize })
        {
            // Perhaps the password store is only locked. A new key would make the old history unreadable for good.
            if (File.Exists(file)) throw new IOException("Der Schlüssel für den gespeicherten Verlauf ist nicht verfügbar.");
            key = RandomNumberGenerator.GetBytes(KeySize);
            await secrets.WriteAsync(key);
        }
        var content = File.Exists(file) ? Decrypt(await File.ReadAllBytesAsync(file), key) : null;
        lock (_lock) _key = key;
        return content;
    }

    public void Save(Content content)
    {
        lock (_lock)
        {
            if (_key == null) return;
            var budget = MaxImageBytes - content.Pinned.Sum(e => (long)(e.Image?.Length ?? 0));
            var recent = content.Recent.Where(e => e.Image == null || (budget -= e.Image.Length) >= 0).ToList();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".tmp";
            File.WriteAllBytes(temp, Encrypt(content with { Recent = recent }, _key));
            File.Move(temp, file, overwrite: true);
        }
    }

    public async Task DeleteAsync()
    {
        lock (_lock)
        {
            _key = null;
            File.Delete(file);
        }
        await secrets.DeleteAsync();
    }

    private static byte[] Encrypt(Content content, byte[] key)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(content);
        var result = new byte[Header.Length + NonceSize + TagSize + plain.Length];
        Header.CopyTo(result, 0);
        var nonce = result.AsSpan(Header.Length, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plain, result.AsSpan(Header.Length + NonceSize + TagSize), result.AsSpan(Header.Length + NonceSize, TagSize), Header);
        CryptographicOperations.ZeroMemory(plain);
        return result;
    }

    private static Content Decrypt(byte[] data, byte[] key)
    {
        try
        {
            if (!data.AsSpan().StartsWith(Header)) throw new CryptographicException("unbekanntes Format");
            var body = data.AsSpan(Header.Length);
            var plain = new byte[body.Length - NonceSize - TagSize];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(body[..NonceSize], body[(NonceSize + TagSize)..], body.Slice(NonceSize, TagSize), plain, Header);
            return JsonSerializer.Deserialize<Content>(plain) ?? throw new JsonException("leer");
        }
        catch (Exception e) when (e is CryptographicException or JsonException or ArgumentException or OverflowException)
        {
            throw new IOException("Der gespeicherte Verlauf ist beschädigt oder gehört zu einem anderen Schlüssel.", e);
        }
    }
}
