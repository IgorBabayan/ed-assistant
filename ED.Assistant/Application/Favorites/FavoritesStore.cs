using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ED.Assistant.Application.Path;

namespace ED.Assistant.Application.Favorites;

/// <summary>
/// <see cref="IFavoritesStore"/> in "favorites.json" next to the settings file.
/// Read once on first use (a few dozen keys); every change is written in the background,
/// one write after another, so the UI thread never waits for the disk.
/// </summary>
internal sealed class FavoritesStore : IFavoritesStore
{
	internal const string FileName = "favorites.json";

	private readonly string _path;
	private readonly Lock _lock = new();
	private HashSet<string>? _keys;
	private Task _saving = Task.CompletedTask;

	public FavoritesStore(IPathFinder pathFinder)
		: this(IOPath.Combine(IOPath.GetDirectoryName(pathFinder.GetConfigPath()) ?? string.Empty, FileName)) { }

	internal FavoritesStore(string path) => _path = path;

	/// <summary>The pending writes; completes when the last change is on disk.</summary>
	internal Task Saving
	{
		get
		{
			lock (_lock)
				return _saving;
		}
	}

	public bool Contains(string key)
	{
		lock (_lock)
			return Keys.Contains(key);
	}

	public void Set(string key, bool isFavorite)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);

		lock (_lock)
		{
			var changed = isFavorite ? Keys.Add(key) : Keys.Remove(key);
			if (!changed)
				return;

			var snapshot = Keys.Order(StringComparer.Ordinal).ToArray();
			_saving = _saving.ContinueWith(_ => Write(snapshot), CancellationToken.None,
				TaskContinuationOptions.None, TaskScheduler.Default);
		}
	}

	private HashSet<string> Keys => _keys ??= Read();

	private HashSet<string> Read()
	{
		try
		{
			if (!File.Exists(_path))
				return new HashSet<string>(StringComparer.Ordinal);

			using var stream = File.OpenRead(_path);
			var keys = JsonSerializer.Deserialize<string[]>(stream) ?? [];
			return new HashSet<string>(keys.Where(k => !string.IsNullOrWhiteSpace(k)), StringComparer.Ordinal);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			// A broken file only loses the stars, it must not break the pages
			Debug.WriteLine($"Favorites: cannot read {_path}: {ex.Message}");
			return new HashSet<string>(StringComparer.Ordinal);
		}
	}

	private void Write(string[] keys)
	{
		try
		{
			var directory = IOPath.GetDirectoryName(_path);
			if (!string.IsNullOrEmpty(directory))
				Directory.CreateDirectory(directory);

			// Temp file + swap, like the settings: a crash mid-write can't leave a broken file
			var tempPath = _path + ".tmp";
			File.WriteAllText(tempPath, JsonSerializer.Serialize(keys));
			File.Move(tempPath, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Debug.WriteLine($"Favorites: cannot write {_path}: {ex.Message}");
		}
	}
}
