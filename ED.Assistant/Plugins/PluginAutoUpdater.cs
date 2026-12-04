using System.Diagnostics;
using System.IO;
using ED.Assistant.Application.Updates;

namespace ED.Assistant.Plugins;

/// <summary>A plugin updated in the background: it runs the new version after the next start.</summary>
public sealed record PluginAutoUpdate(string Key, string Name, string Version);

public interface IPluginAutoUpdater
{
	/// <summary>
	/// Downloads and stages every installed plugin the latest catalog has a newer version of.
	/// Never throws except for cancellation: a plugin that fails is skipped and tried again next time.
	/// </summary>
	Task<IReadOnlyList<PluginAutoUpdate>> UpdateAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Settings → Plugins → "Automatically update plugins": the same catalog, signature and hash checks as the
/// manual "Update" button, run in the background after startup. Updates of running plugins are staged and
/// swapped in on the next start (<see cref="PluginInstaller.ApplyPendingInstalls"/>), so nothing is unloaded
/// while the app runs and startup never waits for the network.
/// </summary>
internal sealed class PluginAutoUpdater(PluginCatalog catalog, IPluginShop shop, IPluginInstaller installer,
	IUpdateService app) : IPluginAutoUpdater
{
	/// <summary>Leaves startup (journal loading, first paint) alone before touching the network.</summary>
	public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(10);

	// Call on the UI thread, like PluginInstaller.InstallAsync: the catalog is updated on the caller's context
	public async Task<IReadOnlyList<PluginAutoUpdate>> UpdateAsync(CancellationToken cancellationToken = default)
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
			Trace.WriteLine($"Plugin auto-update: can't read the catalog: {ex.Message}");
			return [];
		}

		// The catalog belongs to the latest release. Plugins built for a newer app may need host features this
		// one lacks: leave them to the app's own update, after which they update here.
		if (PluginVersions.Parse(offered.AppVersion) is { } released && Normalize(released) > Normalize(app.CurrentVersion))
		{
			Trace.WriteLine($"Plugin auto-update: plugins of v{released} wait for the app update (running v{app.CurrentVersion})");
			return [];
		}

		var updated = new List<PluginAutoUpdate>();
		foreach (var (plugin, entry) in FindUpdates(catalog.Installed, offered.Plugins))
		{
			cancellationToken.ThrowIfCancellationRequested();
			string? package = null;
			try
			{
				package = await shop.DownloadAsync(entry, progress: null, cancellationToken);
				await installer.InstallAsync(package, cancellationToken);
				updated.Add(new PluginAutoUpdate(entry.Id, plugin.Descriptor.Name, entry.Version));
				Trace.WriteLine($"Plugin auto-update: {entry.Id} {plugin.Descriptor.Version} → {entry.Version}");
			}
			catch (Exception ex) when (ex is not OperationCanceledException)
			{
				Trace.WriteLine($"Plugin auto-update: updating {entry.Id} failed: {ex.Message}");
			}
			finally
			{
				TryDelete(package);
			}
		}

		return updated;
	}

	/// <summary>
	/// Installed plugins with a newer version in the catalog for this OS. Plugins the user disabled or is
	/// removing are left alone; a plugin that failed to load is updated (the new version may fix it).
	/// </summary>
	internal static IEnumerable<(InstalledPlugin Plugin, PluginShopEntry Entry)> FindUpdates(
		IReadOnlyList<InstalledPlugin> installed, IReadOnlyList<PluginShopEntry> offered)
	{
		// A copy: installing replaces entries of the catalog's list
		foreach (var plugin in installed.ToList())
		{
			if (plugin.IsRemovalPending || plugin.Status == PluginLoadStatus.Disabled)
				continue;

			var entry = offered.FirstOrDefault(e => e.SupportsCurrentPlatform
			                                        && string.Equals(e.Id, plugin.Descriptor.Key, StringComparison.OrdinalIgnoreCase));
			if (entry is null || PluginVersions.Parse(entry.Version) is not { } version)
				continue;

			// An update already staged counts as installed
			var current = PluginVersions.Parse(plugin.PendingVersion ?? plugin.Descriptor.Version);
			if (current is null || version > current)
				yield return (plugin, entry);
		}
	}

	/// <summary>"Neural Text-to-Speech 1.1.0 and Spansh 1.2.0 are updated. Restart ED Assistant to use them."</summary>
	public static string Describe(IReadOnlyList<PluginAutoUpdate> updates)
	{
		var names = updates.Select(u => $"{u.Name} {u.Version}").ToList();
		var list = names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];
		return names.Count == 1
			? $"{list} is updated. Restart ED Assistant to use it."
			: $"{list} are updated. Restart ED Assistant to use them.";
	}

	// "1.0.46" and 1.0.46.0 are the same release: compare major.minor.build only
	private static Version Normalize(Version version)
		=> new(version.Major, version.Minor, Math.Max(version.Build, 0));

	private static void TryDelete(string? path)
	{
		try
		{
			if (path is not null && File.Exists(path))
				File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Plugin auto-update: can't delete '{path}': {ex.Message}");
		}
	}
}
