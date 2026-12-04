using System.Buffers;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using ED.Assistant.Application.Updates;

namespace ED.Assistant.Plugins;

/// <summary>A plugin offered by plugin-catalog.json, published by CI with every release.</summary>
public sealed class PluginShopEntry
{
	/// <summary>The plugin's key: folder and assembly name ("ED.Assistant.Plugins.Explorer").</summary>
	[JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
	[JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
	[JsonPropertyName("description")] public string? Description { get; set; }
	[JsonPropertyName("version")] public string Version { get; set; } = string.Empty;

	/// <summary>"windows", "linux", "osx"; null or empty for every OS.</summary>
	[JsonPropertyName("platforms")] public List<string>? Platforms { get; set; }

	/// <summary>Package file name, next to the catalog in the same release.</summary>
	[JsonPropertyName("package")] public string Package { get; set; } = string.Empty;
	[JsonPropertyName("size")] public long Size { get; set; }
	[JsonPropertyName("sha256")] public string Sha256 { get; set; } = string.Empty;

	public bool SupportsCurrentPlatform => PluginShopCatalog.SupportsPlatform(Platforms, PluginShopCatalog.CurrentPlatform);
}

public sealed class PluginShopCatalog
{
	public const int CurrentSchemaVersion = 1;
	public const int MaxBytes = 512 * 1024;

	[JsonPropertyName("schemaVersion")] public int SchemaVersion { get; set; } = CurrentSchemaVersion;
	[JsonPropertyName("appVersion")] public string? AppVersion { get; set; }
	[JsonPropertyName("plugins")] public List<PluginShopEntry> Plugins { get; set; } = [];

	public static string CurrentPlatform =>
		OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "osx" : "linux";

	public static bool SupportsPlatform(IReadOnlyCollection<string>? platforms, string platform) =>
		platforms is null || platforms.Count == 0 || platforms.Contains(platform, StringComparer.OrdinalIgnoreCase);

	/// <exception cref="InvalidDataException">Malformed, too new, or with an unsafe entry.</exception>
	public static PluginShopCatalog Parse(ReadOnlySpan<byte> json)
	{
		if (json.Length > MaxBytes)
			throw new InvalidDataException("The plugin catalog is unexpectedly large.");

		if (json.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
			json = json[3..];

		PluginShopCatalog? catalog;
		try
		{
			catalog = JsonSerializer.Deserialize<PluginShopCatalog>(json);
		}
		catch (JsonException ex)
		{
			throw new InvalidDataException("The plugin catalog is not valid JSON.", ex);
		}

		if (catalog is null)
			throw new InvalidDataException("The plugin catalog is empty.");

		if (catalog.SchemaVersion > CurrentSchemaVersion)
			throw new InvalidDataException(
				$"Plugin catalog schema {catalog.SchemaVersion} is newer than this version of ED Assistant supports.");

		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		foreach (var entry in catalog.Plugins)
		{
			if (!PluginPackage.IsValidKey(entry.Id) || !seen.Add(entry.Id))
				throw new InvalidDataException($"Invalid or duplicate plugin '{entry.Id}' in the catalog.");

			if (string.IsNullOrWhiteSpace(entry.Package) || entry.Package.IndexOfAny(['/', '\\', ':']) >= 0
			    || !entry.Package.EndsWith(PluginPackage.Extension, StringComparison.OrdinalIgnoreCase)
			    || entry.Sha256.Length != SHA256.HashSizeInBytes * 2 || entry.Size <= 0)
				throw new InvalidDataException($"Invalid package entry for plugin '{entry.Id}'.");

			if (string.IsNullOrWhiteSpace(entry.Name))
				entry.Name = entry.Id;
		}

		return catalog;
	}
}

/// <param name="SignatureVerified">False only for a catalog given through the override variable without a key.</param>
/// <param name="AppVersion">Version of the app released with these plugins, when the catalog says.</param>
public sealed record PluginShopCatalogResult(IReadOnlyList<PluginShopEntry> Plugins, bool SignatureVerified,
	string? AppVersion = null);

/// <summary>Settings → Plugins → Available: the plugins published with the latest release.</summary>
public interface IPluginShop
{
	/// <summary>False for local builds: no release repository or update key is baked in.</summary>
	bool IsConfigured { get; }

	Task<PluginShopCatalogResult> GetCatalogAsync(CancellationToken cancellationToken = default);

	/// <summary>Downloads a package and checks its size and SHA-256 against the catalog. Returns the file path.</summary>
	Task<string> DownloadAsync(PluginShopEntry entry, IProgress<double>? progress, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reads plugin-catalog.json from the latest GitHub release (one request, no API rate limit) and checks its
/// <c>.sig</c> with the update key: the catalog's SHA-256 values then vouch for every package.
/// </summary>
internal sealed class PluginShop : IPluginShop
{
	public const string CatalogFileName = "plugin-catalog.json";

	/// <summary>A local file or HTTPS URL used instead of the release catalog (testing plugin builds).</summary>
	public const string CatalogOverrideVariable = "ED_ASSISTANT_PLUGIN_CATALOG";

	private static readonly Lazy<HttpClient> SharedHttp = new(() =>
	{
		var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
		client.DefaultRequestHeaders.UserAgent.ParseAdd("ED-Assistant-Plugins");
		return client;
	});

	private readonly string? _catalogLocation;
	private readonly Lazy<UpdateSignatureVerifier?> _verifier;
	private readonly Func<HttpClient> _http;
	private readonly string _downloadDirectory;

	internal PluginShop(string? catalogLocation, Func<UpdateSignatureVerifier?> verifier, Func<HttpClient> http,
		string downloadDirectory)
	{
		_catalogLocation = catalogLocation;
		_verifier = new Lazy<UpdateSignatureVerifier?>(verifier);
		_http = http;
		_downloadDirectory = downloadDirectory;
	}

	public bool IsConfigured => _catalogLocation is not null;

	/// <summary>
	/// Release builds read the catalog of their own repository and require its signature;
	/// the override variable may point anywhere and is checked only when a key is baked in.
	/// </summary>
	public static PluginShop CreateDefault()
	{
		var publicKey = UpdateService.ReadMetadata(UpdateService.PublicKeyMetadataKey);
		var repository = UpdateService.ReadMetadata(UpdateService.RepositoryMetadataKey);

		var location = Environment.GetEnvironmentVariable(CatalogOverrideVariable) is { Length: > 0 } overridden
			? overridden
			: repository is not null && publicKey is not null
				? $"https://github.com/{repository}/releases/latest/download/{CatalogFileName}"
				: null;

		return new PluginShop(location, () => UpdateSignatureVerifier.TryCreate(publicKey), () => SharedHttp.Value,
			IOPath.Combine(IOPath.GetTempPath(), "ed-assistant-plugins"));
	}

	public async Task<PluginShopCatalogResult> GetCatalogAsync(CancellationToken cancellationToken = default)
	{
		var location = _catalogLocation ?? throw new InvalidOperationException("The plugin catalog isn't available in this build.");
		var bytes = await ReadSmallAsync(location, PluginShopCatalog.MaxBytes, required: true, cancellationToken)
		            ?? throw new InvalidDataException("The plugin catalog is empty.");

		var verified = false;
		if (_verifier.Value is { } verifier)
		{
			var signature = await ReadSmallAsync(location + UpdateSignatureVerifier.SignatureExtension,
				UpdateSignatureVerifier.MaxSignatureSize, required: false, cancellationToken);

			if (signature is null || !verifier.VerifyHash(SHA256.HashData(bytes), signature))
				throw new InvalidDataException("The plugin catalog signature is missing or invalid. Nothing will be installed from it.");

			verified = true;
		}

		var catalog = PluginShopCatalog.Parse(bytes);
		return new PluginShopCatalogResult(catalog.Plugins, verified, catalog.AppVersion);
	}

	public async Task<string> DownloadAsync(PluginShopEntry entry, IProgress<double>? progress,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(entry);
		var location = _catalogLocation ?? throw new InvalidOperationException("The plugin catalog isn't available in this build.");

		var directory = Directory.CreateDirectory(_downloadDirectory).FullName;
		var target = IOPath.Combine(directory, entry.Package);
		var partial = target + ".part";

		byte[] sha256;
		long length;
		try
		{
			(sha256, length) = await DownloadToAsync(location, entry, partial, progress, cancellationToken);
		}
		catch
		{
			// A cancelled or broken download leaves nothing behind
			TryDelete(partial);
			throw;
		}

		if (length != entry.Size || !Convert.ToHexString(sha256).Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
		{
			TryDelete(partial);
			throw new InvalidDataException($"{entry.Package} failed its integrity check (size or SHA-256 mismatch).");
		}

		File.Move(partial, target, overwrite: true);
		return target;
	}

	private async Task<(byte[] Sha256, long Length)> DownloadToAsync(string location, PluginShopEntry entry, string path,
		IProgress<double>? progress, CancellationToken cancellationToken)
	{
		await using var destination = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

		var source = Sibling(location, entry.Package);
		if (IsHttps(source, out var url))
		{
			using var response = await _http().GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			response.EnsureSuccessStatusCode();
			EnsureHttps(response);
			await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
			return await CopyAsync(stream, destination, entry.Size, progress, cancellationToken);
		}

		await using var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
		return await CopyAsync(file, destination, entry.Size, progress, cancellationToken);
	}

	/// <summary>A file next to the catalog: in the same release, or the same local folder.</summary>
	internal static string Sibling(string catalogLocation, string fileName)
	{
		if (IsHttps(catalogLocation, out var url))
			return new Uri(url, Uri.EscapeDataString(fileName)).ToString();

		return IOPath.Combine(IOPath.GetDirectoryName(IOPath.GetFullPath(catalogLocation))!, fileName);
	}

	// Copies, hashes and reports progress in one pass; stops reading past the announced size
	private static async Task<(byte[] Sha256, long Length)> CopyAsync(Stream source, Stream destination, long expected,
		IProgress<double>? progress, CancellationToken cancellationToken)
	{
		using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
		var buffer = ArrayPool<byte>.Shared.Rent(81920);
		try
		{
			long total = 0;
			int read;
			while ((read = await source.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
			{
				total += read;
				if (total > expected)
					throw new InvalidDataException("The plugin package is larger than the catalog says.");

				hash.AppendData(buffer, 0, read);
				await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
				progress?.Report((double)total / expected);
			}

			return (hash.GetHashAndReset(), total);
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
	}

	private async Task<byte[]?> ReadSmallAsync(string location, int maxBytes, bool required, CancellationToken cancellationToken)
	{
		if (IsHttps(location, out var url))
		{
			using var response = await _http().GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
			if (!required && response.StatusCode == System.Net.HttpStatusCode.NotFound)
				return null;

			response.EnsureSuccessStatusCode();
			EnsureHttps(response);
			if (response.Content.Headers.ContentLength > maxBytes)
				throw new InvalidDataException("The plugin catalog is unexpectedly large.");

			var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
			return bytes.Length > maxBytes ? throw new InvalidDataException("The plugin catalog is unexpectedly large.") : bytes;
		}

		if (Uri.TryCreate(location, UriKind.Absolute, out var other) && !other.IsFile)
			throw new InvalidDataException("The plugin catalog must be an HTTPS URL or a local file.");

		if (!File.Exists(location))
			return required ? throw new FileNotFoundException("The plugin catalog was not found.", location) : null;

		if (new FileInfo(location).Length > maxBytes)
			throw new InvalidDataException("The plugin catalog is unexpectedly large.");

		return await File.ReadAllBytesAsync(location, cancellationToken);
	}

	private static void EnsureHttps(HttpResponseMessage response)
	{
		if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
			throw new InvalidDataException("The plugin download was redirected to a non-HTTPS location.");
	}

	private static bool IsHttps(string location, out Uri url)
		=> Uri.TryCreate(location, UriKind.Absolute, out url!) && url.Scheme == Uri.UriSchemeHttps;

	private static void TryDelete(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}
}
