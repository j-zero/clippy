using System.Security.Cryptography;
using System.Text;
using Clippy.Core.Updates;

namespace Clippy.Core.Tests;

public class UpdateManifestTests
{
    private const string Good = """{"product": "clippy", "version": "1.2.3", "files": {"linux-x64": {"name": "a.tar.gz", "sha256": "00", "size": 5}}}""";
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    private byte[] Sign(string content) => _key.SignData(Encoding.UTF8.GetBytes(content), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    private UpdateManifest Read(string content, byte[]? signature = null) =>
        UpdateManifest.Read(Encoding.UTF8.GetBytes(content), signature ?? Sign(content), _key.ExportSubjectPublicKeyInfoPem());

    [Fact]
    public void A_signed_manifest_is_read()
    {
        var m = Read(Good);
        Assert.Equal((new Version(1, 2, 3), "a.tar.gz", 5L), (m.Version, m.Files["linux-x64"].Name, m.Files["linux-x64"].Size));
    }

    /// <summary>Made with openssl like a real release; the private key was thrown away.</summary>
    [Fact]
    public void Signatures_made_by_openssl_are_understood()
    {
        const string key = """
            -----BEGIN PUBLIC KEY-----
            MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEpraSAkmOatoqYqROKraJ4moLaJ8h
            wTBbFrjNGAX7t/i5tgmaRq9oP+3gUc9x5B97rYKL1VGdrKg1c6Vi0MIS1g==
            -----END PUBLIC KEY-----
            """;
        const string signature = "MEYCIQCSw0aXr3zQvBYf5AI4Ezpuz4Ht8wsg/o2x1V/CFUHt4wIhAI5174SPEqJyh4Z5+SH2D485NotwbEchhwMhvGA7rAP7";
        var content = """{"product": "clippy", "version": "1.2.3", "files": {}}"""u8.ToArray();
        Assert.Equal(new Version(1, 2, 3), UpdateManifest.Read(content, Convert.FromBase64String(signature), key).Version);
    }

    [Fact]
    public void Any_change_or_another_key_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => Read(Good.Replace("1.2.3", "1.2.4"), Sign(Good)));
        Assert.Throws<InvalidDataException>(() => Read(Good, []));
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Read(Encoding.UTF8.GetBytes(Good), Sign(Good), other.ExportSubjectPublicKeyInfoPem()));
    }

    [Theory]
    [InlineData("\"clippy\"", "\"kb\"")] [InlineData("1.2.3", "1.2")] [InlineData("a.tar.gz", "../a")] [InlineData("\"a.tar.gz\"", "null")] [InlineData("5}", "0}")] [InlineData("{", "[")]
    public void Signed_but_unusable_content_is_rejected(string old, string replacement) =>
        Assert.Throws<InvalidDataException>(() => Read(Good.Replace(old, replacement)));
}
