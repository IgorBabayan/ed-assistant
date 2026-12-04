using System.Diagnostics;
using System.IO;

namespace ED.Assistant.Plugins;

/// <summary>
/// Plugins shipped inside the app (projects with <c>EdPluginBundled</c> set: Explorer and Market Connector),
/// published by CI into <see cref="FolderName"/> next to the executable (macOS: in the bundle's resources). Every other plugin is only offered
/// for download in Settings → Plugins.
/// <para>
/// At startup they are copied into the user's plugins folder, where they behave like any installed plugin:
/// enabled by default, updatable from the catalog, removable. A bundled plugin the user removed is not brought
/// back (<see cref="InstalledListFile"/> remembers what was installed once); an app update that ships a newer
/// version replaces an older installed one.
/// </para>
/// </summary>
internal static class BundledPlugins
{
	/// <summary>The folder next to the executable holding one folder per bundled plugin.</summary>
	public const string FolderName = "plugins";

	/// <summary>In the plugins folder: keys of the bundled plugins installed once, one per line.</summary>
	public const string InstalledListFile = ".bundled";

	public static string DefaultSource => SourceFor(AppContext.BaseDirectory, OperatingSystem.IsMacOS());

	/// <summary>
	/// Next to the executable; on macOS in the app bundle's <c>Contents/Resources</c> (the executable is in
	/// <c>Contents/MacOS</c>), because code signing allows only code, not plugin folders, in <c>Contents/MacOS</c>.
	/// </summary>
	internal static string SourceFor(string appDirectory, bool macOS)
		=> macOS
			? IOPath.GetFullPath(IOPath.Combine(appDirectory, "..", "Resources", FolderName))
			: IOPath.Combine(appDirectory, FolderName);

	/// <summary>
	/// Installs the bundled plugins of <paramref name="source"/> into <paramref name="root"/>.
	/// Call before the plugins are discovered, while nothing of theirs is loaded. Never throws.
	/// </summary>
	/// <param name="readVersion">The version of the plugin in a folder (key, folder); reads its assembly by default.</param>
	/// <returns>Keys of the plugins installed or updated.</returns>
	public static IReadOnlyList<string> Install(string source, string root, Func<string, string, string?>? readVersion = null)
	{
		readVersion ??= ReadAssemblyVersion;
		var changed = new List<string>();

		try
		{
			// Nothing bundled (debug builds, or the plugins folder is the app's own folder)
			if (!Directory.Exists(source)
			    || string.Equals(IOPath.GetFullPath(source).TrimEnd(IOPath.DirectorySeparatorChar),
				    IOPath.GetFullPath(root).TrimEnd(IOPath.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
				return changed;

			Directory.CreateDirectory(root);
			var installedOnce = ReadInstalledList(root);
			var listChanged = false;

			foreach (var bundled in Directory.GetDirectories(source).Order(StringComparer.OrdinalIgnoreCase))
			{
				var key = IOPath.GetFileName(bundled);
				if (key.StartsWith('_') || key.StartsWith('.') || !File.Exists(IOPath.Combine(bundled, key + ".dll")))
					continue;

				try
				{
					if (InstallOne(root, key, bundled, installedOnce, readVersion))
						changed.Add(key);
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					// Retried on the next start
					Trace.WriteLine($"Installing the bundled plugin '{key}' failed: {ex.Message}");
				}

				// Only once it is really there: a failed copy is retried on the next start
				if (Directory.Exists(IOPath.Combine(root, key)) && installedOnce.Add(key))
					listChanged = true;
			}

			if (listChanged)
				WriteInstalledList(root, installedOnce);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Installing the bundled plugins failed: {ex.Message}");
		}

		return changed;
	}

	private static bool InstallOne(string root, string key, string bundled, HashSet<string> installedOnce,
		Func<string, string, string?> readVersion)
	{
		var target = IOPath.Combine(root, key);

		if (Directory.Exists(target))
		{
			// The user is removing it: leave it to the uninstaller
			if (File.Exists(IOPath.Combine(target, PluginLoader.REMOVAL_MARKER)))
				return false;

			// Same or newer (e.g. updated from the catalog): keep it
			var shipped = PluginVersions.Parse(readVersion(key, bundled));
			var installed = PluginVersions.Parse(readVersion(key, target));
			if (shipped is null || (installed is not null && shipped <= installed))
				return false;
		}
		else if (installedOnce.Contains(key))
		{
			return false; // removed by the user
		}

		// Copy next to the target first, so a failure never leaves a half-copied plugin behind
		var staging = IOPath.Combine(root, PluginInstaller.StagingFolder, Guid.NewGuid().ToString("N"));
		try
		{
			CopyDirectory(bundled, staging);
			if (!PluginInstaller.TryReplace(root, target, staging))
				throw new IOException($"'{target}' is in use.");
		}
		finally
		{
			PluginInstaller.TryDeleteDirectory(staging);
			PluginInstaller.TryDeleteIfEmpty(IOPath.Combine(root, PluginInstaller.StagingFolder));
		}

		Trace.WriteLine($"Installed the bundled plugin '{key}'");
		return true;
	}

	internal static HashSet<string> ReadInstalledList(string root)
	{
		var path = IOPath.Combine(root, InstalledListFile);
		var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (!File.Exists(path))
			return keys;

		foreach (var line in File.ReadLines(path))
		{
			var key = line.Trim();
			if (key.Length > 0)
				keys.Add(key);
		}

		return keys;
	}

	private static void WriteInstalledList(string root, IEnumerable<string> keys)
		=> File.WriteAllLines(IOPath.Combine(root, InstalledListFile), keys.Order(StringComparer.OrdinalIgnoreCase));

	private static void CopyDirectory(string source, string target)
	{
		Directory.CreateDirectory(target);
		foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
			Directory.CreateDirectory(IOPath.Combine(target, IOPath.GetRelativePath(source, dir)));

		foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
			File.Copy(file, IOPath.Combine(target, IOPath.GetRelativePath(source, file)), overwrite: true);
	}

	private static string? ReadAssemblyVersion(string key, string directory)
		=> PluginLoader.Describe(key, directory, IOPath.Combine(directory, key + ".dll")).Version;
}

internal static class PluginVersions
{
	/// <summary>"1.2.0", "1.2.0-beta" and "1.2.0+abc" all compare as 1.2.0.</summary>
	public static Version? Parse(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
			return null;

		var core = value.Split('-', '+')[0].Trim().TrimStart('v', 'V');
		return Version.TryParse(core, out var version) ? version : null;
	}
}
