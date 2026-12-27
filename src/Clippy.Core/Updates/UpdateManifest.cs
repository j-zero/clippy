using System.Security.Cryptography;
using System.Text.Json;

namespace Clippy.Core.Updates;

public sealed record UpdateFile(string Name, string Sha256, long Size);

/// <summary>Describes a release. Only what carries a valid signature becomes an object, so nothing unchecked can be used.</summary>
public sealed record UpdateManifest(Version Version, IReadOnlyDictionary<string, UpdateFile> Files)
{
    /// <summary>Part of the signed content, so signatures for other programs made with the same key are worthless here.</summary>
    public const string Product = "clippy";

    private sealed record Raw(string Product, string Version, Dictionary<string, UpdateFile> Files);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    };

    /// <param name="signature">ECDSA over SHA-256 in the DER format openssl writes.</param>
    /// <exception cref="InvalidDataException">The signature or the content is not valid.</exception>
    public static UpdateManifest Read(byte[] content, byte[] signature, string publicKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(publicKeyPem);
        if (!key.VerifyData(content, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence))
            throw new InvalidDataException("Die Signatur der Update-Informationen ist ungültig.");
        Raw raw;
        try { raw = JsonSerializer.Deserialize<Raw>(content, Json) ?? throw new JsonException("leer"); }
        catch (JsonException e) { throw new InvalidDataException("Die Update-Informationen sind beschädigt: " + e.Message, e); }
        if (raw.Product != Product || !Version.TryParse(raw.Version, out var version) || version.Build < 0)
            throw new InvalidDataException("Die Update-Informationen passen nicht zu Clippy.");
        if (raw.Files.Values.Any(f => f.Size <= 0 || f.Name.Length == 0 || f.Name.IndexOfAny(['/', '\\', '%', '?', '#']) >= 0 || f.Name.StartsWith('.')))
            throw new InvalidDataException("Die Update-Informationen enthalten ungültige Dateien.");
        return new UpdateManifest(version, raw.Files);
    }
}
