using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json.Serialization;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using ED.Assistant.Application.Notifications;
using Material.Icons;

namespace ED.Assistant.Application.Updates;

internal sealed class UpdateService : IUpdateService
{
	// Written by CI: dotnet publish -p:UpdateRepository=owner/repo (see ED.Assistant.csproj)
	internal const string RepositoryMetadataKey = "UpdateRepository";

	// Written by CI: dotnet publish -p:UpdatePublicKey=<base64 DER> (see installer/update-signing.sh)
	internal const string PublicKeyMetadataKey = "UpdatePublicKey";

	internal const string RateLimitedMessage = "GitHub's request limit was reached, please try again later.";

	private const string ReleaseTagPathMarker = "/releases/tag/";

	private static readonly Lazy<HttpClient> SharedHttp = new(() => CreateHttpClient(null, followRedirects: true));
	private static readonly Lazy<HttpClient> SharedProbeHttp = new(() => CreateHttpClient(null, followRedirects: false));

	private readonly IUpdateInstaller _installer;
	private readonly AlertService _alerts;
	private readonly HttpClient _http;
	private readonly HttpClient _probeHttp;

	// Imported on the first update only, keeps startup free of crypto work
	private readonly Lazy<UpdateSignatureVerifier?> _verifier =
		new(() => UpdateSignatureVerifier.TryCreate(ReadMetadata(PublicKeyMetadataKey)));

	public UpdateService(IUpdateInstaller installer, AlertService alerts)
	{
		_installer = installer;
		_alerts = alerts;
		_http = SharedHttp.Value;
		_probeHttp = SharedProbeHttp.Value;
		CurrentVersion = ReadCurrentVersion();
		Repository = ReadMetadata(RepositoryMetadataKey);
	}

	/// <summary>Tests: a fixed repository/version and a fake network.</summary>
	internal UpdateService(IUpdateInstaller installer, AlertService alerts, string? repository, Version currentVersion,
		HttpMessageHandler handler)
	{
		_installer = installer;
		_alerts = alerts;
		_http = CreateHttpClient(handler, followRedirects: true);
		_probeHttp = _http; // a fake handler never follows redirects on its own
		CurrentVersion = Normalize(currentVersion);
		Repository = repository;
	}

	public Version CurrentVersion { get; }

	private string? Repository { get; }

	public bool IsSupported => Repository is not null;

	public async Task<UpdateRelease?> FindNewerReleaseAsync(CancellationToken cancellationToken = default)
	{
		if (Repository is null)
			return null;

		// github.com/<repo>/releases/latest redirects to .../releases/tag/<tag>. Unlike api.github.com it has no
		// 60 requests/hour limit, so the usual "nothing new" answer costs one HEAD request and no API quota
		var tag = await FindLatestTagAsync(Repository, cancellationToken);
		if (tag is null || !TryParseVersion(tag, out var version) || version <= CurrentVersion)
			return null;

		// Only a real update needs the asset list (names, sizes, download URLs) from the API
		using var request = new HttpRequestMessage(HttpMethod.Get,
			$"https://api.github.com/repos/{Repository}/releases/tags/{Uri.EscapeDataString(tag)}");
		request.Headers.Accept.ParseAdd("application/vnd.github+json");

		using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
		if (response.StatusCode == HttpStatusCode.NotFound)
			return null; // deleted between the two requests

		ThrowIfRateLimited(response);
		response.EnsureSuccessStatusCode();

		var release = await response.Content.ReadFromJsonAsync<GitHubRelease>(cancellationToken);
		if (release is null || !TryParseVersion(release.TagName, out version) || version <= CurrentVersion)
			return null;

		var assets = (release.Assets ?? [])
			.Select(a => new UpdateAsset(a.Name, new Uri(a.BrowserDownloadUrl), a.Size))
			.ToList();

		return new UpdateRelease(version, new Uri(release.HtmlUrl), assets);
	}

	/// <summary>The tag /releases/latest redirects to, or null when nothing is published.</summary>
	private async Task<string?> FindLatestTagAsync(string repository, CancellationToken cancellationToken)
	{
		using var request = new HttpRequestMessage(HttpMethod.Head, $"https://github.com/{repository}/releases/latest");
		using var response = await _probeHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
			cancellationToken);

		if (response.StatusCode == HttpStatusCode.NotFound)
			return null;

		ThrowIfRateLimited(response);

		var status = (int)response.StatusCode;
		if (status is >= 300 and < 400)
			return ParseReleaseTag(response.Headers.Location);

		response.EnsureSuccessStatusCode();
		return null; // 2xx without a redirect: no release yet
	}

	/// <summary>"https://github.com/o/r/releases/tag/v1.0.87" → "v1.0.87"; anything else (e.g. ".../releases") → null.</summary>
	internal static string? ParseReleaseTag(Uri? location)
	{
		if (location is null)
			return null;

		var path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
		var index = path.LastIndexOf(ReleaseTagPathMarker, StringComparison.OrdinalIgnoreCase);
		if (index < 0)
			return null;

		var tag = Uri.UnescapeDataString(path[(index + ReleaseTagPathMarker.Length)..].TrimEnd('/'));
		return tag.Length == 0 || tag.Contains('/') ? null : tag;
	}

	private static void ThrowIfRateLimited(HttpResponseMessage response)
	{
		if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
			throw new HttpRequestException(RateLimitedMessage, null, response.StatusCode);
	}

	public async Task CheckAndInstallAsync(CancellationToken cancellationToken = default)
	{
		UpdateRelease? release;
		try
		{
			release = await FindNewerReleaseAsync(cancellationToken);
		}
		catch (OperationCanceledException)
		{
			return;
		}
		catch (HttpRequestException ex)
		{
			// Offline or rate limited at startup: nothing the user has to act on, the next start checks again
			// (Settings → "Check for updates" still reports it)
			Trace.WriteLine($"Auto-update check skipped: {ex.Message}");
			return;
		}
		catch (Exception ex)
		{
			// Updating is best effort: a failure must never break the app
			Trace.WriteLine($"Auto-update check failed: {ex}");
			_alerts.Notify("Update failed", ex.Message, MaterialIconKind.AlertCircleOutline);
			return;
		}

		if (release is not null)
			await InstallAsync(release, cancellationToken);
	}

	public async Task<bool> InstallAsync(UpdateRelease release, CancellationToken cancellationToken = default)
	{
		try
		{
			var asset = _installer.SelectAsset(release);
			var verifier = _verifier.Value;
			if (asset is null || verifier is null)
			{
				// Portable zip, dev run, read-only location...: can't replace ourselves, just tell the user.
				// No public key baked in (local build): nothing can be verified, so never auto-install either.
				_alerts.Notify("Update available",
					$"ED Assistant v{release.Version} is available on the GitHub Releases page.",
					MaterialIconKind.Update);
				return false;
			}

			// Fetch the small signature first: an unsigned release fails before the big download
			var signatureAsset = UpdateSignatureVerifier.FindSignature(release, asset)
			                     ?? throw new InvalidDataException(
				                     $"v{release.Version} has no signature for {asset.Name}, not installing it.");
			var signature = await DownloadSignatureAsync(signatureAsset, cancellationToken);

			_alerts.Notify("Downloading update", $"ED Assistant v{release.Version}…", MaterialIconKind.Download);
			var (file, sha256) = await DownloadAsync(asset, cancellationToken);

			if (!verifier.VerifyHash(sha256, signature))
			{
				TryDelete(file);
				throw new InvalidDataException($"Signature check failed for {asset.Name}, not installing it.");
			}

			_installer.StartInstall(file);

			_alerts.Notify("Installing update", $"ED Assistant will restart as v{release.Version}.",
				MaterialIconKind.Update);

			// Let the toast show for a moment; the installer/script waits for this process to exit.
			// Not cancellable from here on: the installer is already waiting for us to exit.
			await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None);
			await Dispatcher.UIThread.InvokeAsync(() =>
			{
				if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
					desktop.Shutdown();
			});
			return true;
		}
		catch (OperationCanceledException)
		{
			return false;
		}
		catch (Exception ex)
		{
			// Updating is best effort: a failure must never break the app
			Trace.WriteLine($"Update failed: {ex}");
			_alerts.Notify("Update failed", ex.Message, MaterialIconKind.AlertCircleOutline);
			return false;
		}
	}

	private async Task<byte[]> DownloadSignatureAsync(UpdateAsset asset, CancellationToken cancellationToken)
	{
		if (asset.Size is <= 0 or > UpdateSignatureVerifier.MaxSignatureSize)
			throw new InvalidDataException($"{asset.Name} is not a valid signature.");

		var signature = await _http.GetByteArrayAsync(asset.DownloadUrl, cancellationToken);
		if (signature.Length != asset.Size)
			throw new IOException($"Download of {asset.Name} is incomplete.");

		return signature;
	}

	private async Task<(string File, byte[] Sha256)> DownloadAsync(UpdateAsset asset,
		CancellationToken cancellationToken)
	{
		var folder = global::System.IO.Path.Combine(global::System.IO.Path.GetTempPath(), "ed-assistant-update");
		try
		{
			// Leftovers from a previous update
			if (Directory.Exists(folder))
				Directory.Delete(folder, recursive: true);
		}
		catch (IOException)
		{
		}

		Directory.CreateDirectory(folder);
		var target = global::System.IO.Path.Combine(folder, asset.Name);
		var partial = target + ".part";

		byte[] sha256;
		using (var response = await _http.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead,
			       cancellationToken))
		{
			response.EnsureSuccessStatusCode();
			await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
			await using var destination = File.Create(partial);
			sha256 = await UpdateSignatureVerifier.CopyAndHashAsync(source, destination, cancellationToken);
		}

		if (asset.Size > 0 && new FileInfo(partial).Length != asset.Size)
			throw new IOException($"Download of {asset.Name} is incomplete.");

		File.Move(partial, target, overwrite: true);
		return (target, sha256);
	}

	private static void TryDelete(string file)
	{
		try
		{
			File.Delete(file);
		}
		catch (IOException)
		{
		}
		catch (UnauthorizedAccessException)
		{
		}
	}

	private static HttpClient CreateHttpClient(HttpMessageHandler? handler, bool followRedirects)
	{
		handler ??= new SocketsHttpHandler { AllowAutoRedirect = followRedirects };
		var client = new HttpClient(handler, disposeHandler: true)
		{
			// The probe is a single HEAD: don't let a stalled connection hold the startup check for minutes
			Timeout = followRedirects ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(30)
		};
		// GitHub rejects API requests without a User-Agent
		client.DefaultRequestHeaders.UserAgent.ParseAdd("ED-Assistant-Updater");
		return client;
	}

	private static Version ReadCurrentVersion()
		=> Normalize(Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0));

	/// <summary>Build metadata stamped in by CI (also read by the plugin shop).</summary>
	internal static string? ReadMetadata(string key)
		=> Assembly.GetEntryAssembly()?
			.GetCustomAttributes<AssemblyMetadataAttribute>()
			.FirstOrDefault(a => a.Key == key)?.Value is { Length: > 0 } value
			? value
			: null;

	private static bool TryParseVersion(string? tag, out Version version)
	{
		version = new Version(0, 0);
		if (string.IsNullOrWhiteSpace(tag) || !Version.TryParse(tag.TrimStart('v', 'V'), out var parsed))
			return false;

		version = Normalize(parsed);
		return true;
	}

	// The assembly says 1.0.42.0, the tag says 1.0.42: compare major.minor.build only
	private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

	private sealed record GitHubRelease(
		[property: JsonPropertyName("tag_name")] string TagName,
		[property: JsonPropertyName("html_url")] string HtmlUrl,
		[property: JsonPropertyName("assets")] IReadOnlyList<GitHubAsset>? Assets);

	private sealed record GitHubAsset(
		[property: JsonPropertyName("name")] string Name,
		[property: JsonPropertyName("browser_download_url")] string BrowserDownloadUrl,
		[property: JsonPropertyName("size")] long Size);
}