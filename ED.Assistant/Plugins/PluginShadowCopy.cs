using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace ED.Assistant.Plugins;

/// <summary>
/// Plugins run from a copy of their folder (<c>_runtime/&lt;key&gt;/&lt;build&gt;</c>), never from the folder they are
/// installed in. The loaded assemblies and native libraries lock only the copy (Windows), so the installed folder can
/// be updated or deleted while the app runs. A copy is made once per build and reused on every later start; copies of
/// builds that are no longer installed are deleted at the next start, when nothing holds them.
/// </summary>
internal static class PluginShadowCopy
{
	public const string FolderName = "_runtime";

	/// <summary>Written last into a finished copy: a copy without it was interrupted and is made again.</summary>
	internal const string ReadyMarker = ".ready";

	/// <summary>
	/// The folder to load <paramref name="descriptor"/> from: the copy of its current build, made now if missing.
	/// Off the UI thread: the first copy of a large plugin (native libraries) takes a moment.
	/// </summary>
	public static string Prepare(string root, PluginDescriptor descriptor)
	{
		var target = IOPath.Combine(root, FolderName, descriptor.Key, Fingerprint(descriptor.Directory));
		if (File.Exists(IOPath.Combine(target, ReadyMarker)))
			return target;

		// A leftover of an interrupted copy (it is not loaded: the marker is written before the swap)
		PluginInstaller.TryDeleteDirectory(target);

		var temp = target + ".tmp-" + Guid.NewGuid().ToString("N");
		try
		{
			CopyDirectory(descriptor.Directory, temp);
			File.WriteAllText(IOPath.Combine(temp, ReadyMarker), string.Empty);
			Directory.CreateDirectory(IOPath.GetDirectoryName(target)!);
			Directory.Move(temp, target);
		}
		catch (IOException) when (File.Exists(IOPath.Combine(target, ReadyMarker)))
		{
			// Another load of the same build finished first: its copy is as good
		}
		finally
		{
			PluginInstaller.TryDeleteDirectory(temp);
		}

		return target;
	}

	/// <summary>
	/// Deletes every copy except <paramref name="keep"/> (full paths). Call at startup, after the enabled plugins are
	/// loaded: copies of updated, removed or disabled plugins are unlocked then. Never throws.
	/// </summary>
	public static void Cleanup(string root, IReadOnlyCollection<string> keep)
	{
		var runtimeRoot = IOPath.Combine(root, FolderName);
		try
		{
			if (!Directory.Exists(runtimeRoot))
				return;

			var kept = new HashSet<string>(keep.Select(IOPath.GetFullPath), PathComparer);
			foreach (var pluginFolder in Directory.GetDirectories(runtimeRoot))
			{
				foreach (var build in Directory.GetDirectories(pluginFolder))
				{
					if (!kept.Contains(IOPath.GetFullPath(build)))
						PluginInstaller.TryDeleteDirectory(build);
				}

				PluginInstaller.TryDeleteIfEmpty(pluginFolder);
			}

			PluginInstaller.TryDeleteIfEmpty(runtimeRoot);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Cleaning up plugin copies failed: {ex.Message}");
		}
	}

	/// <summary>
	/// Identifies a build from file sizes and times only (no file is read), so checking it costs a directory listing.
	/// An update replaces the whole folder, so any changed file changes it.
	/// </summary>
	internal static string Fingerprint(string directory)
	{
		long size = 0, latest = 0;
		var count = 0;
		foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories))
		{
			if (IsSkipped(file.Name))
				continue;

			count++;
			size += file.Length;
			latest = Math.Max(latest, file.LastWriteTimeUtc.Ticks);
		}

		return string.Create(CultureInfo.InvariantCulture, $"{count:x}-{size:x}-{latest:x}");
	}

	private static void CopyDirectory(string source, string target)
	{
		Directory.CreateDirectory(target);
		foreach (var file in Directory.EnumerateFiles(source))
		{
			var name = IOPath.GetFileName(file);
			if (!IsSkipped(name))
				File.Copy(file, IOPath.Combine(target, name));
		}

		foreach (var directory in Directory.EnumerateDirectories(source))
			CopyDirectory(directory, IOPath.Combine(target, IOPath.GetFileName(directory)));
	}

	// Host markers, not part of the build
	private static bool IsSkipped(string fileName) => fileName is PluginLoader.REMOVAL_MARKER or ReadyMarker;

	private static StringComparer PathComparer =>
		OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
}
