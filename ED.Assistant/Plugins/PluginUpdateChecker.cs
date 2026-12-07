using System.Diagnostics;
using ED.Assistant.Application.Updates;

namespace ED.Assistant.Plugins;

/// <summary>A newer version of an installed plugin, offered by the release catalog.</summary>
public sealed record PluginUpdate(string Key, string Name, string Version);

public interface IPluginUpdateChecker
{
	/// <summary>The last catalog read by <see cref="CheckAsync"/>, or null; Settings → Plugins shows its updates.</summary>
	PluginShopCatalogResult? Latest { get; }

	/// <summary>
	/// Reads the release catalog and returns the plugin updates not announced yet in this app run.
	/// Nothing is downloaded or installed: updates are only installed with the "Update" button in
	/// Settings → Plugins. Never throws except for cancellation.
	/// </summary>
	Task<IReadOnlyList<PluginUpdate>> CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Looks for new plugin versions after startup and then every <see cref="CheckInterval"/>, so a release
/// published while the app runs is announced too. One small signed request per check; each version is
/// announced once per run.
/// </summary>
internal sealed class PluginUpdateChecker(IPluginCatalog catalog, IPluginShop shop, IUpdateService app)
	: IPluginUpdateChecker
{
	/// <summary>Leaves startup (journal loading, first paint) alone before touching the network.</summary>
	public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(10);

	/// <summary>Between two checks while the app runs.</summary>
	public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

	private readonly HashSet<string> _announced = new(StringComparer.OrdinalIgnoreCase);

	public PluginShopCatalogResult? Latest { get; private set; }

	public async Task<IReadOnlyList<PluginUpdate>> CheckAsync(CancellationToken cancellationToken = default)
	{
		if (!shop.IsConfigured)
			return [];

		PluginShopCatalogResult offered;
		try
		{
			offered = await shop.GetCatalogAsync(cancellationToken);
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			Trace.WriteLine($"Plugin update check: can't read the catalog: {ex.Message}");
			return [];
		}

		Latest = offered;

		// The catalog belongs to the latest release. Plugins built for a newer app may need host features this
		// one lacks: they are announced after the app's own update.
		if (WaitsForAppUpdate(offered.AppVersion, app.CurrentVersion))
		{
			Trace.WriteLine($"Plugin update check: plugins of v{offered.AppVersion} wait for the app update (running v{app.CurrentVersion})");
			return [];
		}

		var updates = new List<PluginUpdate>();
		foreach (var (plugin, entry) in FindUpdates(catalog.Installed, offered.Plugins))
		{
			if (_announced.Add(entry.Id + "@" + entry.Version))
				updates.Add(new PluginUpdate(entry.Id, plugin.Descriptor.Name, entry.Version));
		}

		return updates;
	}

	/// <summary>
	/// Installed plugins with a newer version in the catalog for this OS. Plugins the user disabled or is removing
	/// are not announced (their "Update" button still shows); a plugin that failed to load is (the new version may fix it).
	/// </summary>
	internal static IEnumerable<(InstalledPlugin Plugin, PluginShopEntry Entry)> FindUpdates(
		IReadOnlyList<InstalledPlugin> installed, IReadOnlyList<PluginShopEntry> offered)
	{
		foreach (var plugin in installed)
		{
			if (plugin.IsRemovalPending || plugin.Status == PluginLoadStatus.Disabled)
				continue;

			var entry = offered.FirstOrDefault(e => e.SupportsCurrentPlatform
			                                        && string.Equals(e.Id, plugin.Descriptor.Key, StringComparison.OrdinalIgnoreCase));
			if (entry is null || PluginVersions.Parse(entry.Version) is not { } version)
				continue;

			// An update already installed and waiting for the restart counts as installed
			var current = PluginVersions.Parse(plugin.PendingVersion ?? plugin.Descriptor.Version);
			if (current is null || version > current)
				yield return (plugin, entry);
		}
	}

	/// <summary>The catalog was released with a newer app than this one.</summary>
	internal static bool WaitsForAppUpdate(string? catalogAppVersion, Version running)
		=> PluginVersions.Parse(catalogAppVersion) is { } released && Normalize(released) > Normalize(running);

	/// <summary>"Spansh v1.1.0 is available. Update it in Settings → Plugins."</summary>
	public static string Describe(IReadOnlyList<PluginUpdate> updates)
	{
		var names = updates.Select(u => $"{u.Name} v{u.Version}").ToList();
		var list = names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];
		return names.Count == 1
			? $"{list} is available. Update it in Settings → Plugins."
			: $"{list} are available. Update them in Settings → Plugins.";
	}

	// "1.0.46" and 1.0.46.0 are the same release: compare major.minor.build only
	private static Version Normalize(Version version)
		=> new(version.Major, version.Minor, Math.Max(version.Build, 0));
}
