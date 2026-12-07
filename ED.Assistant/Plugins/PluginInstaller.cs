using System.Diagnostics;
using System.IO;

namespace ED.Assistant.Plugins;

public enum PluginInstallResult
{
	/// <summary>On disk and in the catalog, ready to load (see <see cref="IPluginRuntime.ReloadAsync"/>).</summary>
	Installed,

	/// <summary>
	/// The plugin's folder is locked by another program (an editor, an antivirus scan), so the update is swapped in
	/// on the next start. A running plugin doesn't lock it: plugins run from a copy (<see cref="PluginShadowCopy"/>).
	/// </summary>
	PendingRestart
}

public sealed record PluginInstallOutcome(PluginInstallResult Result, InstalledPlugin Plugin);

public interface IPluginInstaller
{
	/// <summary>Installs or updates a plugin from a package (see <see cref="PluginPackage"/>).</summary>
	/// <exception cref="InvalidDataException">Not a valid plugin package.</exception>
	/// <exception cref="InvalidOperationException">The plugin is being removed.</exception>
	Task<PluginInstallOutcome> InstallAsync(string packagePath, CancellationToken cancellationToken = default);
}

internal sealed class PluginInstaller(PluginCatalog catalog) : IPluginInstaller
{
	public const string PendingFolder = "_pending";
	public const string StagingFolder = "_staging";

	private sealed record Placement(PluginDescriptor Descriptor, bool IsPending);

	// Call on the UI thread: the catalog is updated after the file work, on the caller's context
	public async Task<PluginInstallOutcome> InstallAsync(string packagePath, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(packagePath);

		var key = await Task.Run(() => PluginPackage.ReadKey(packagePath), cancellationToken);
		var existing = catalog.Find(key);
		if (existing is { IsRemovalPending: true })
			throw new InvalidOperationException(
				$"{existing.Descriptor.Name} will be removed on the next start. Restart ED Assistant, then install it again.");

		// Running plugins run from a copy of their folder: the folder itself can be replaced while they run
		var placement = await Task.Run(() => Place(catalog.Root, packagePath, key, cancellationToken), cancellationToken);

		if (placement.IsPending)
		{
			// Keeps showing the installed version, marked as updated after restart
			var current = existing ?? new InstalledPlugin(placement.Descriptor);
			current.PendingVersion = placement.Descriptor.Version;
			if (existing is null)
				catalog.AddOrReplace(current);

			return new PluginInstallOutcome(PluginInstallResult.PendingRestart, current);
		}

		// Still the running version until the runtime reloads it
		var installed = new InstalledPlugin(placement.Descriptor)
		{
			Status = existing?.Status ?? PluginLoadStatus.Disabled,
			Error = existing?.Error
		};
		catalog.AddOrReplace(installed);
		return new PluginInstallOutcome(PluginInstallResult.Installed, installed);
	}

	/// <summary>
	/// Moves updates staged by a previous session (their folder was locked) into place. Call before the plugins
	/// are discovered, while nothing of theirs is loaded. Never throws: a failed swap is retried on the next start.
	/// </summary>
	public static void ApplyPendingInstalls(string root)
	{
		var pendingRoot = IOPath.Combine(root, PendingFolder);
		try
		{
			if (Directory.Exists(pendingRoot))
			{
				foreach (var pending in Directory.GetDirectories(pendingRoot))
				{
					var target = IOPath.Combine(root, IOPath.GetFileName(pending));
					try
					{
						if (!TryReplace(root, target, pending))
							Trace.WriteLine($"Pending plugin update '{pending}' could not be applied, retrying on the next start.");
					}
					catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
					{
						Trace.WriteLine($"Pending plugin update '{pending}' failed: {ex.Message}");
					}
				}

				if (!Directory.EnumerateFileSystemEntries(pendingRoot).Any())
					Directory.Delete(pendingRoot);
			}
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Applying pending plugin updates failed: {ex.Message}");
		}

		// Leftovers of an install interrupted by a crash
		TryDeleteDirectory(IOPath.Combine(root, StagingFolder));
	}

	private static Placement Place(string root, string packagePath, string key, CancellationToken cancellationToken)
	{
		var staging = IOPath.Combine(root, StagingFolder, Guid.NewGuid().ToString("N"));
		try
		{
			PluginPackage.Extract(packagePath, staging, cancellationToken);
			cancellationToken.ThrowIfCancellationRequested();

			var target = IOPath.Combine(root, key);
			if (MoveIfMissing(staging, target) || TryReplace(root, target, staging))
				return new Placement(Describe(key, target), IsPending: false);

			// Its folder is locked: swap it in on the next start
			var pending = IOPath.Combine(root, PendingFolder, key);
			TryDeleteDirectory(pending); // an older pending update of the same plugin
			Directory.CreateDirectory(IOPath.GetDirectoryName(pending)!);
			Directory.Move(staging, pending);
			return new Placement(Describe(key, pending), IsPending: true);
		}
		finally
		{
			TryDeleteDirectory(staging);
			TryDeleteIfEmpty(IOPath.Combine(root, StagingFolder));
		}
	}

	private static bool MoveIfMissing(string source, string target)
	{
		if (Directory.Exists(target))
			return false;

		Directory.Move(source, target);
		return true;
	}

	/// <summary>
	/// Replaces <paramref name="target"/> with <paramref name="source"/> using two renames, so a failure leaves
	/// the old version in place. The plugin's data folder (<c>_data</c>) is separate and untouched.
	/// </summary>
	internal static bool TryReplace(string root, string target, string source)
	{
		if (!Directory.Exists(target))
		{
			Directory.Move(source, target);
			return true;
		}

		var stagingRoot = Directory.CreateDirectory(IOPath.Combine(root, StagingFolder)).FullName;
		var old = IOPath.Combine(stagingRoot, Guid.NewGuid().ToString("N") + "-old");
		try
		{
			Directory.Move(target, old);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return false; // locked
		}

		try
		{
			Directory.Move(source, target);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Directory.Move(old, target);
			return false;
		}

		TryDeleteDirectory(old);
		return true;
	}

	private static PluginDescriptor Describe(string key, string directory)
		=> PluginLoader.Describe(key, directory, IOPath.Combine(directory, key + ".dll"));

	internal static void TryDeleteDirectory(string path)
	{
		try
		{
			if (Directory.Exists(path))
				Directory.Delete(path, recursive: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Can't delete '{path}': {ex.Message}");
		}
	}

	internal static void TryDeleteIfEmpty(string path)
	{
		try
		{
			if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
				Directory.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Another install is using it
		}
	}
}
