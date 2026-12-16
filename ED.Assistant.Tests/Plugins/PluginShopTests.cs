using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ED.Assistant.Application.Updates;
using ED.Assistant.Plugins;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;

namespace ED.Assistant.Tests.Plugins;

public sealed class PluginShopTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-shop-");

    private string CatalogPath => Path.Combine(_folder.FullName, PluginShop.CatalogFileName);
    private string DownloadDirectory => Path.Combine(_folder.FullName, "downloads");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Parse_ValidCatalog_ReadsEveryField()
    {
        var catalog = PluginShopCatalog.Parse(Encoding.UTF8.GetBytes("""
            {
              "schemaVersion": 1,
              "appVersion": "1.0.42",
              "plugins": [{
                "id": "ED.Assistant.Plugins.LinuxTextToSpeech",
                "name": "Linux Text-to-Speech",
                "description": "Speaks",
                "version": "1.0.0",
                "platforms": ["linux"],
                "package": "ED.Assistant.Plugins.LinuxTextToSpeech-1.0.42.zip",
                "size": 1234,
                "sha256": "e97ac941788bd372d15d84d1643259ac4268eef44145cfa7b4b1f5da870b96be"
              }]
            }
            """));

        var entry = Assert.Single(catalog.Plugins);
        Assert.Equal("1.0.42", catalog.AppVersion);
        Assert.Equal("ED.Assistant.Plugins.LinuxTextToSpeech", entry.Id);
        Assert.Equal("Linux Text-to-Speech", entry.Name);
        Assert.Equal("Speaks", entry.Description);
        Assert.Equal("1.0.0", entry.Version);
        Assert.Equal(new[] { "linux" }, entry.Platforms);
        Assert.Equal(1234, entry.Size);
    }

    [Fact]
    public void Parse_AcceptsAByteOrderMark_AndDefaultsTheName()
    {
        var json = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(CatalogJson(Entry()))).ToArray();

        var entry = Assert.Single(PluginShopCatalog.Parse(json).Plugins);
        Assert.Equal(Key, entry.Name);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("""{ "schemaVersion": 99, "plugins": [] }""")]
    public void Parse_UnusableCatalog_IsRejected(string json)
        => Assert.Throws<InvalidDataException>(() => PluginShopCatalog.Parse(Encoding.UTF8.GetBytes(json)));

    [Theory]
    [InlineData("""{ "id": "bad id", "package": "p.zip", "size": 1, "sha256": "%SHA%" }""")]
    [InlineData("""{ "id": "Good.Id", "package": "../p.zip", "size": 1, "sha256": "%SHA%" }""")]
    [InlineData("""{ "id": "Good.Id", "package": "p.exe", "size": 1, "sha256": "%SHA%" }""")]
    [InlineData("""{ "id": "Good.Id", "package": "p.zip", "size": 0, "sha256": "%SHA%" }""")]
    [InlineData("""{ "id": "Good.Id", "package": "p.zip", "size": 1, "sha256": "abc" }""")]
    public void Parse_UnsafeEntry_IsRejected(string entry)
    {
        var json = $$"""{ "plugins": [{{entry.Replace("%SHA%", new string('a', 64))}}] }""";

        Assert.Throws<InvalidDataException>(() => PluginShopCatalog.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void Parse_DuplicateEntry_IsRejected()
    {
        var json = CatalogJson(Entry(), Entry());

        Assert.Throws<InvalidDataException>(() => PluginShopCatalog.Parse(Encoding.UTF8.GetBytes(json)));
    }

    [Theory]
    [InlineData(null, "linux", true)]
    [InlineData(new string[0], "windows", true)]
    [InlineData(new[] { "windows" }, "windows", true)]
    [InlineData(new[] { "Windows" }, "windows", true)]
    [InlineData(new[] { "windows" }, "linux", false)]
    [InlineData(new[] { "windows", "linux" }, "linux", true)]
    public void SupportsPlatform(string[]? platforms, string platform, bool expected)
        => Assert.Equal(expected, PluginShopCatalog.SupportsPlatform(platforms, platform));

    [Fact]
    public void IsConfigured_WithoutLocation_IsFalse()
    {
        var shop = new PluginShop(null, () => null, () => new HttpClient(), DownloadDirectory);

        Assert.False(shop.IsConfigured);
    }

    [Fact]
    public async Task GetCatalogAsync_WithoutKey_ReadsAnUnsignedLocalCatalog()
    {
        File.WriteAllText(CatalogPath, CatalogJson(Entry()));
        var shop = CreateShop(verifier: null);

        var result = await shop.GetCatalogAsync();

        Assert.False(result.SignatureVerified);
        Assert.Equal(Key, Assert.Single(result.Plugins).Id);
    }

    [Fact]
    public async Task GetCatalogAsync_WithKey_AcceptsAValidSignature()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var bytes = Encoding.UTF8.GetBytes(CatalogJson(Entry()));
        File.WriteAllBytes(CatalogPath, bytes);
        File.WriteAllBytes(CatalogPath + ".sig", Sign(key, bytes));

        var result = await CreateShop(VerifierFor(key)).GetCatalogAsync();

        Assert.True(result.SignatureVerified);
        Assert.Single(result.Plugins);
    }

    [Fact]
    public async Task GetCatalogAsync_WithKey_RejectsATamperedCatalog()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signed = Encoding.UTF8.GetBytes(CatalogJson(Entry()));
        File.WriteAllBytes(CatalogPath + ".sig", Sign(key, signed));
        File.WriteAllText(CatalogPath, CatalogJson(Entry(sha256: new string('b', 64))));

        await Assert.ThrowsAsync<InvalidDataException>(() => CreateShop(VerifierFor(key)).GetCatalogAsync());
    }

    [Fact]
    public async Task GetCatalogAsync_WithKey_RejectsAMissingSignature()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(CatalogPath, CatalogJson(Entry()));

        await Assert.ThrowsAsync<InvalidDataException>(() => CreateShop(VerifierFor(key)).GetCatalogAsync());
    }

    [Fact]
    public async Task GetCatalogAsync_MissingCatalog_Throws()
        => await Assert.ThrowsAsync<FileNotFoundException>(() => CreateShop(verifier: null).GetCatalogAsync());

    [Fact]
    public async Task DownloadAsync_MatchingPackage_IsCopiedAndReportsProgress()
    {
        var package = CreatePackage(_folder.FullName, fileName: "Sample-1.0.0.zip");
        var entry = EntryFor(package);
        var reports = new List<double>();

        var downloaded = await CreateShop(verifier: null).DownloadAsync(entry, new SyncProgress(reports));

        Assert.Equal(File.ReadAllBytes(package), File.ReadAllBytes(downloaded));
        Assert.StartsWith(DownloadDirectory, downloaded);
        Assert.Equal(1.0, reports[^1]);
        Assert.False(File.Exists(downloaded + ".part"));
    }

    [Fact]
    public async Task DownloadAsync_HashMismatch_IsRejectedAndLeavesNothing()
    {
        var package = CreatePackage(_folder.FullName, fileName: "Sample-1.0.0.zip");
        var entry = EntryFor(package);
        entry.Sha256 = new string('0', 64);

        await Assert.ThrowsAsync<InvalidDataException>(() => CreateShop(verifier: null).DownloadAsync(entry, null));

        Assert.Empty(Directory.GetFiles(DownloadDirectory));
    }

    [Fact]
    public async Task DownloadAsync_LargerThanTheCatalogSays_IsRejected()
    {
        var package = CreatePackage(_folder.FullName, fileName: "Sample-1.0.0.zip");
        var entry = EntryFor(package);
        entry.Size -= 1;

        await Assert.ThrowsAsync<InvalidDataException>(() => CreateShop(verifier: null).DownloadAsync(entry, null));
        Assert.Empty(Directory.GetFiles(DownloadDirectory));
    }

    [Fact]
    public void Sibling_ResolvesNextToTheCatalog()
    {
        Assert.Equal("https://github.com/o/r/releases/latest/download/Plugin-1.0.zip",
            PluginShop.Sibling("https://github.com/o/r/releases/latest/download/plugin-catalog.json", "Plugin-1.0.zip"));

        Assert.Equal(Path.Combine(_folder.FullName, "Plugin-1.0.zip"), PluginShop.Sibling(CatalogPath, "Plugin-1.0.zip"));
    }

    private PluginShop CreateShop(UpdateSignatureVerifier? verifier)
        => new(CatalogPath, () => verifier, () => throw new InvalidOperationException("No HTTP in tests"), DownloadDirectory);

    private static UpdateSignatureVerifier VerifierFor(ECDsa key)
        => UpdateSignatureVerifier.TryCreate(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()))!;

    // What installer/update-signing.sh produces: DER ECDSA over the SHA-256
    private static byte[] Sign(ECDsa key, byte[] data)
        => key.SignHash(SHA256.HashData(data), DSASignatureFormat.Rfc3279DerSequence);

    private static PluginShopEntry Entry(string id = Key, string? sha256 = null) => new()
    {
        Id = id,
        Version = "1.0.0",
        Package = $"{id}-1.0.0.zip",
        Size = 10,
        Sha256 = sha256 ?? new string('a', 64)
    };

    private static PluginShopEntry EntryFor(string package)
    {
        var bytes = File.ReadAllBytes(package);
        return new PluginShopEntry
        {
            Id = Key,
            Version = "1.0.0",
            Package = Path.GetFileName(package),
            Size = bytes.Length,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes))
        };
    }

    private static string CatalogJson(params PluginShopEntry[] entries)
        => JsonSerializer.Serialize(new PluginShopCatalog { Plugins = [.. entries] });

    // Progress<T> posts to the thread pool; this reports inline so the test can read the values
    private sealed class SyncProgress(List<double> reports) : IProgress<double>
    {
        public void Report(double value) => reports.Add(value);
    }
}
