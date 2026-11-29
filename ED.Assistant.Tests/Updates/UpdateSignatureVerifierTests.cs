using System.Security.Cryptography;
using System.Text;
using ED.Assistant.Application.Updates;

namespace ED.Assistant.Tests.Updates;

public sealed class UpdateSignatureVerifierTests
{
    // Produced by the openssl CLI exactly like installer/update-signing.sh does:
    //   openssl dgst -sha256 -sign key.pem -out payload.sig payload.bin
    private static readonly byte[] Payload = "ED Assistant v1.0.42 update payload"u8.ToArray();

    private const string OpenSslEcPublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE5b+SOiWaaDpyAXnX05HYKMjJjGoMJo6x4l0xFtDGGZ1qsEQdO+y1DAKzWdEr99qLRtqV2tTSnShnyq+psCXB6Q==";

    private const string OpenSslEcSignature =
        "MEYCIQC3TeWXRUb53+qi+z5DVSs2Xt8JVyhQoitoFnpTI87YxAIhAJjxXBSel7C7ct9b67HJGKazqRdzgWCKbLdmNZX13bJY";

    private const string OpenSslRsaPublicKey =
        "MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEApuK+89AO9IA5Fh+6DicyF5HHuwBfaG4UfZQPCV+9zBXCnH8xWbDCcQpRcKw3vPMDKLy4Uc8hV5KSttS8PPlhGNRcmYzFtCMk81NbeURJNbSI5EwL/Qsk3fMgLcC3V57yLUJBkkWmDg3NqO4E010twVY622lxsX72s7jhkDCN6ieqLMbNbTEpd8WVE4VlsJimhPdBXQxS9BqJlGKyaCmdeSRdbHYponjM1mGSA3hY8zkJrITr7jv2TEzeIEcPvMulK8oR4CGvBDHeMEj01buIxYei6VKRlLxGdxQhKsh90RW7ct2LqntJeITnX0ztrp36nhPFG9oK4v2pnEq/aWi31wIDAQAB";

    private const string OpenSslRsaSignature =
        "UywTlSIbMohD0dwr0Rk5pB3FPGqnzbKOX0p/i5NalH5OLYHt4BgM4iRAc4i4M3WlldLOxUH8WB2COOCXsWBdx/e7nzuGOJLR2LVpOQhH71jdmxe6BZ9VCS2M1uUSIhIwWA7xQcTRjz1/sVpJjc2EIWrdl/IQWmkFG7RNst5znqcJKFqWKUWCwktRbSOIooERj5gNd1HXoSNFfvVj7R3gOUB/h6u1vkNpJ1BEOUR7lnjKoC1vSP63y+FXuUIZLZlCPSL0CfVBDyh88fD07CCFIOrEaqnBF2291ejYHzPMFuGOG0XZarmQmr4mcvTJC1LU/9H1QeOysrSHhRhrRtOiiw==";

    [Theory]
    [InlineData(OpenSslEcPublicKey, OpenSslEcSignature)]
    [InlineData(OpenSslRsaPublicKey, OpenSslRsaSignature)]
    public void VerifyHash_OpenSslSignature_IsValid(string publicKey, string signature)
    {
        var verifier = UpdateSignatureVerifier.TryCreate(publicKey);

        Assert.NotNull(verifier);
        Assert.True(verifier.VerifyHash(SHA256.HashData(Payload), Convert.FromBase64String(signature)));
    }

    [Theory]
    [InlineData(OpenSslEcPublicKey, OpenSslEcSignature)]
    [InlineData(OpenSslRsaPublicKey, OpenSslRsaSignature)]
    public void VerifyHash_TamperedPayload_IsRejected(string publicKey, string signature)
    {
        var tampered = Payload.ToArray();
        tampered[^1] ^= 1;

        var verifier = UpdateSignatureVerifier.TryCreate(publicKey)!;

        Assert.False(verifier.VerifyHash(SHA256.HashData(tampered), Convert.FromBase64String(signature)));
    }

    [Fact]
    public void VerifyHash_SignatureFromAnotherKey_IsRejected()
    {
        var verifier = UpdateSignatureVerifier.TryCreate(OpenSslRsaPublicKey)!;

        Assert.False(verifier.VerifyHash(SHA256.HashData(Payload), Convert.FromBase64String(OpenSslEcSignature)));
    }

    [Fact]
    public void VerifyHash_EcdsaPemKey_IsValid()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var hash = SHA256.HashData(Payload);
        var signature = key.SignHash(hash, DSASignatureFormat.Rfc3279DerSequence);

        var verifier = UpdateSignatureVerifier.TryCreate(key.ExportSubjectPublicKeyInfoPem());

        Assert.NotNull(verifier);
        Assert.True(verifier.VerifyHash(hash, signature));
    }

    [Fact]
    public void VerifyHash_RsaPkcs1Keys_AreValid()
    {
        using var key = RSA.Create(2048);
        var hash = SHA256.HashData(Payload);
        var signature = key.SignHash(hash, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        // "BEGIN RSA PUBLIC KEY" PEM and raw PKCS#1 DER
        var fromPem = UpdateSignatureVerifier.TryCreate(key.ExportRSAPublicKeyPem());
        var fromDer = UpdateSignatureVerifier.TryCreate(Convert.ToBase64String(key.ExportRSAPublicKey()));

        Assert.NotNull(fromPem);
        Assert.NotNull(fromDer);
        Assert.True(fromPem.VerifyHash(hash, signature));
        Assert.True(fromDer.VerifyHash(hash, signature));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not base64 !!")]
    [InlineData("AAAA")]
    [InlineData("-----BEGIN PUBLIC KEY-----\nAAAA\n-----END PUBLIC KEY-----")]
    public void TryCreate_InvalidKey_ReturnsNull(string? publicKey)
        => Assert.Null(UpdateSignatureVerifier.TryCreate(publicKey));

    [Fact]
    public void TryCreate_WeakRsaKey_ReturnsNull()
    {
        using var key = RSA.Create(1024);

        Assert.Null(UpdateSignatureVerifier.TryCreate(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo())));
    }

    [Fact]
    public void TryCreate_PrivateKey_ReturnsNull()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.Null(UpdateSignatureVerifier.TryCreate(Convert.ToBase64String(key.ExportPkcs8PrivateKey())));
    }

    [Fact]
    public void VerifyHash_MalformedInput_ReturnsFalse()
    {
        var verifier = UpdateSignatureVerifier.TryCreate(OpenSslEcPublicKey)!;
        var hash = SHA256.HashData(Payload);

        Assert.False(verifier.VerifyHash(hash, []));
        Assert.False(verifier.VerifyHash(hash, [1, 2, 3]));
        Assert.False(verifier.VerifyHash(hash, new byte[UpdateSignatureVerifier.MaxSignatureSize + 1]));
        Assert.False(verifier.VerifyHash(hash.AsSpan(0, 16), Convert.FromBase64String(OpenSslEcSignature)));
    }

    [Fact]
    public void FindSignature_ReturnsMatchingSigAsset()
    {
        var setup = Asset("ED.Assistant-1.0.42-win-x64-setup.exe");
        var signature = Asset("ED.Assistant-1.0.42-win-x64-setup.exe.SIG");
        var release = Release(Asset("ED.Assistant-1.0.42-win-x64.zip.sig"), setup, signature);

        Assert.Same(signature, UpdateSignatureVerifier.FindSignature(release, setup));
    }

    [Fact]
    public void FindSignature_Unsigned_ReturnsNull()
    {
        var appImage = Asset("ED.Assistant-1.0.42-x86_64.AppImage");
        var release = Release(appImage, Asset("ED.Assistant-1.0.42-osx-arm64.dmg.sig"));

        Assert.Null(UpdateSignatureVerifier.FindSignature(release, appImage));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(81920)]
    [InlineData(81920 * 3 + 17)]
    public async Task CopyAndHashAsync_CopiesAndHashesInOnePass(int length)
    {
        var data = new byte[length];
        Random.Shared.NextBytes(data);
        using var source = new MemoryStream(data);
        using var destination = new MemoryStream();

        var hash = await UpdateSignatureVerifier.CopyAndHashAsync(source, destination);

        Assert.Equal(data, destination.ToArray());
        Assert.Equal(SHA256.HashData(data), hash);
    }

    [Fact]
    public async Task CopyAndHashAsync_Cancelled_Throws()
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes("payload"));
        using var destination = new MemoryStream();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => UpdateSignatureVerifier.CopyAndHashAsync(source, destination, new CancellationToken(true)));
    }

    private static UpdateAsset Asset(string name)
        => new(name, new Uri($"https://example.invalid/{Uri.EscapeDataString(name)}"), 1);

    private static UpdateRelease Release(params UpdateAsset[] assets)
        => new(new Version(1, 0, 42), new Uri("https://example.invalid/release"), assets);
}
