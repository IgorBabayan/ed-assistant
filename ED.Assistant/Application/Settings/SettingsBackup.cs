using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ED.Assistant.Application.Path;

namespace ED.Assistant.Application.Settings;

/// <summary>Backs up the app's and plugins' settings to a .zip, and restores one.</summary>
public interface ISettingsBackup
{
	/// <summary>Writes every settings file there is to <paramref name="zip"/>; returns how many.</summary>
	Task<int> WriteAsync(Stream zip, CancellationToken cancellationToken = default);

	/// <summary>
	/// Checks a backup and keeps its files to be put in place at the next start; returns how many.
	/// Throws <see cref="InvalidDataException"/> with a message for the user when it isn't a usable backup.
	/// </summary>
	Task<int> StageRestoreAsync(Stream zip, CancellationToken cancellationToken = default);
}

/// <summary>
/// Settings → General → Backup. A backup holds config.json (journal folder, voice and its
/// announcements, hotkeys, add-ons), the sidebar, favorites, engineering plan and overlay layout,
/// and each plugin's settings (settings.*.json: API keys included, so keep the file private).
/// Caches, sign-ins and databases are left out.
/// <para>
/// A restore never overwrites files the running app may save again on exit: they are checked
/// (names, size, valid JSON), kept in "restore-pending" next to config.json, and moved into place
/// by <see cref="ApplyPending"/> at the next start, before anything reads them.
/// </para>
/// </summary>
internal sealed partial class SettingsBackup : ISettingsBackup
{
	internal const string ManifestName = "ed-assistant-backup.json";
	internal const string PendingFolder = "restore-pending";
	internal const int Format = 1;
	internal const long MaxFileSize = 4 * 1024 * 1024;

	/// <summary>The app's settings files, next to config.json.</summary>
	internal static readonly string[] AppFiles = ["config.json", "sidebar.json", "favorites.json", "engineering.json", "overlay.json"];

	private readonly string _configDirectory;
	private readonly string _pluginDataRoot;

	public SettingsBackup(IPathFinder paths)
		: this(IOPath.GetDirectoryName(paths.GetConfigPath()) ?? string.Empty, DefaultPluginDataRoot)
	{
	}

	internal SettingsBackup(string configDirectory, string pluginDataRoot)
	{
		_configDirectory = configDirectory;
		_pluginDataRoot = pluginDataRoot;
	}

	/// <summary>Where plugins keep their data: one folder per plugin id.</summary>
	internal static string DefaultPluginDataRoot => IOPath.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ed-assistant", "plugins", "_data");

	public async Task<int> WriteAsync(Stream zip, CancellationToken cancellationToken = default)
	{
		var files = Collect().ToList();
		using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
		{
			foreach (var (entryName, path) in files)
			{
				cancellationToken.ThrowIfCancellationRequested();
				var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
				await using var target = entry.Open();
				await using var source = File.OpenRead(path);
				await source.CopyToAsync(target, cancellationToken);
			}

			var manifest = new JsonObject
			{
				["app"] = "ED Assistant",
				["format"] = Format,
				["created"] = DateTimeOffset.UtcNow.ToString("O"),
				["files"] = new JsonArray([.. files.Select(f => JsonValue.Create(f.Entry))])
			};
			var manifestEntry = archive.CreateEntry(ManifestName, CompressionLevel.Optimal);
			await using var stream = manifestEntry.Open();
			await stream.WriteAsync(Encoding.UTF8.GetBytes(manifest.ToJsonString()), cancellationToken);
		}
		return files.Count;
	}

	public async Task<int> StageRestoreAsync(Stream zip, CancellationToken cancellationToken = default)
	{
		ZipArchive archive;
		try
		{
			archive = new ZipArchive(zip, ZipArchiveMode.Read, leaveOpen: true);
		}
		catch (InvalidDataException)
		{
			throw new InvalidDataException("This isn't a .zip file.");
		}

		using (archive)
		{
			if (archive.GetEntry(ManifestName) is not { } manifest || !await IsManifestAsync(manifest, cancellationToken))
				throw new InvalidDataException("This .zip isn't an ED Assistant settings backup.");

			// Everything is read and checked before anything is written
			var files = new List<(string Target, byte[] Content)>();
			foreach (var entry in archive.Entries)
			{
				cancellationToken.ThrowIfCancellationRequested();
				if (entry.FullName == ManifestName || entry.FullName.EndsWith('/'))
					continue;
				if (TargetOf(entry.FullName) is not { } relative)
					throw new InvalidDataException($"The backup holds a file ED Assistant doesn't restore: {entry.FullName}");
				if (entry.Length > MaxFileSize)
					throw new InvalidDataException($"{entry.FullName} is too large for a settings file.");

				var content = await ReadAllAsync(entry, cancellationToken);
				try
				{
					using var _ = JsonDocument.Parse(content);
				}
				catch (JsonException)
				{
					throw new InvalidDataException($"{entry.FullName} in the backup is damaged.");
				}
				files.Add((relative, content));
			}

			if (files.Count == 0)
				throw new InvalidDataException("The backup has no settings in it.");

			var pending = IOPath.Combine(_configDirectory, PendingFolder);
			if (Directory.Exists(pending))
				Directory.Delete(pending, recursive: true);
			foreach (var (relative, content) in files)
			{
				var path = IOPath.Combine(pending, relative);
				Directory.CreateDirectory(IOPath.GetDirectoryName(path)!);
				await File.WriteAllBytesAsync(path, content, cancellationToken);
			}
			return files.Count;
		}
	}

	/// <summary>
	/// At start, before anything reads the settings: moves a staged restore into place. Never
	/// throws; a file that can't be moved stays where it was and is tried again next start.
	/// </summary>
	public static int ApplyPending(string configDirectory, string pluginDataRoot)
	{
		var pending = IOPath.Combine(configDirectory, PendingFolder);
		if (!Directory.Exists(pending))
			return 0;

		var moved = 0;
		try
		{
			foreach (var path in Directory.EnumerateFiles(pending, "*", SearchOption.AllDirectories))
			{
				var relative = IOPath.GetRelativePath(pending, path).Replace('\\', '/');
				if (TargetPath(relative, configDirectory, pluginDataRoot) is not { } target)
					continue;
				Directory.CreateDirectory(IOPath.GetDirectoryName(target)!);
				File.Move(path, target, overwrite: true);
				moved++;
			}
			Directory.Delete(pending, recursive: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Restoring settings failed: {ex.Message}");
		}
		return moved;
	}

	/// <summary>(name in the zip, file) of every settings file there is.</summary>
	private IEnumerable<(string Entry, string Path)> Collect()
	{
		foreach (var name in AppFiles)
		{
			var path = IOPath.Combine(_configDirectory, name);
			if (File.Exists(path))
				yield return ($"app/{name}", path);
		}

		if (!Directory.Exists(_pluginDataRoot))
			yield break;
		foreach (var folder in Directory.EnumerateDirectories(_pluginDataRoot).Order(StringComparer.Ordinal))
		{
			var id = IOPath.GetFileName(folder);
			if (!PluginId().IsMatch(id))
				continue;
			foreach (var path in Directory.EnumerateFiles(folder, "settings.*.json").Order(StringComparer.Ordinal))
			{
				var file = IOPath.GetFileName(path);
				if (SettingsFile().IsMatch(file))
					yield return ($"plugins/{id}/{file}", path);
			}
		}
	}

	/// <summary>"app/config.json" or "plugins/&lt;id&gt;/settings.X.json" as a path under the pending folder; null for anything else.</summary>
	internal static string? TargetOf(string entryName)
	{
		var parts = entryName.Split('/');
		return parts switch
		{
			["app", var file] when AppFiles.Contains(file, StringComparer.Ordinal) => IOPath.Combine("app", file),
			["plugins", var id, var file] when PluginId().IsMatch(id) && SettingsFile().IsMatch(file) => IOPath.Combine("plugins", id, file),
			_ => null
		};
	}

	private static string? TargetPath(string relative, string configDirectory, string pluginDataRoot) =>
		relative.Split('/') switch
		{
			["app", var file] when AppFiles.Contains(file, StringComparer.Ordinal) => IOPath.Combine(configDirectory, file),
			["plugins", var id, var file] when PluginId().IsMatch(id) && SettingsFile().IsMatch(file) => IOPath.Combine(pluginDataRoot, id, file),
			_ => null
		};

	private static async Task<bool> IsManifestAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
	{
		if (entry.Length > MaxFileSize)
			return false;
		try
		{
			var node = JsonNode.Parse(await ReadAllAsync(entry, cancellationToken));
			return node?["app"]?.GetValue<string>() == "ED Assistant" && node["format"]?.GetValue<int>() is { } format && format <= Format;
		}
		catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
		{
			return false;
		}
	}

	private static async Task<byte[]> ReadAllAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
	{
		await using var stream = entry.Open();
		using var buffer = new MemoryStream();
		await stream.CopyToAsync(buffer, cancellationToken);
		return buffer.ToArray();
	}

	// A plugin id is a folder name: no separators, no "." or ".."
	[GeneratedRegex(@"^(?!\.{1,2}$)[A-Za-z0-9._-]{1,100}$")]
	private static partial Regex PluginId();

	[GeneratedRegex(@"^settings\.[A-Za-z0-9_]{1,100}\.json$")]
	private static partial Regex SettingsFile();
}
