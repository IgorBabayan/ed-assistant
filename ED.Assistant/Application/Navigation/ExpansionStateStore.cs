using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ED.Assistant.Application.Path;

namespace ED.Assistant.Application.Navigation;

/// <summary>
/// <see cref="IExpansionStateStore"/> in "expansion.json" next to the settings file. Read once on first use;
/// a change only touches memory and queues a write in the background, one after another, and a write already
/// superseded by a newer change is skipped, so a click never waits for the disk.
/// </summary>
internal sealed class ExpansionStateStore : IExpansionStateStore
{
	internal const string FileName = "expansion.json";

	private readonly string _path;
	private readonly Lock _lock = new();
	private Dictionary<string, bool>? _state;
	private int _version;
	private Task _saving = Task.CompletedTask;

	public ExpansionStateStore(IPathFinder pathFinder)
		: this(IOPath.Combine(IOPath.GetDirectoryName(pathFinder.GetConfigPath()) ?? string.Empty, FileName)) { }

	internal ExpansionStateStore(string path) => _path = path;

	/// <summary>The pending writes; completes when the last change is on disk.</summary>
	internal Task Saving
	{
		get
		{
			lock (_lock)
				return _saving;
		}
	}

	public bool IsExpanded(string key, bool defaultValue)
	{
		lock (_lock)
			return State.TryGetValue(key, out var isExpanded) ? isExpanded : defaultValue;
	}

	public void SetExpanded(string key, bool isExpanded, bool defaultValue)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(key);

		lock (_lock)
		{
			// The default needs no entry: the file only holds what the commander changed
			var changed = isExpanded == defaultValue
				? State.Remove(key)
				: !State.TryGetValue(key, out var stored) || stored != isExpanded;

			if (!changed)
				return;

			if (isExpanded != defaultValue)
				State[key] = isExpanded;

			QueueWrite();
		}
	}

	public IReadOnlyList<KeyValuePair<string, bool>> GetAll(string prefix)
	{
		lock (_lock)
		{
			var result = new List<KeyValuePair<string, bool>>();
			foreach (var pair in State)
			{
				if (pair.Key.StartsWith(prefix, StringComparison.Ordinal))
					result.Add(pair);
			}

			return result;
		}
	}

	public void Forget(string prefix, string? keepPrefix = null)
	{
		lock (_lock)
		{
			List<string>? removed = null;
			foreach (var key in State.Keys)
			{
				if (key.StartsWith(prefix, StringComparison.Ordinal) &&
					(keepPrefix is null || !key.StartsWith(keepPrefix, StringComparison.Ordinal)))
					(removed ??= []).Add(key);
			}

			if (removed is null)
				return;

			foreach (var key in removed)
				State.Remove(key);

			QueueWrite();
		}
	}

	private Dictionary<string, bool> State => _state ??= Read();

	// Called inside _lock
	private void QueueWrite()
	{
		var version = ++_version;
		_saving = _saving.ContinueWith(_ => Write(version), CancellationToken.None,
			TaskContinuationOptions.None, TaskScheduler.Default);
	}

	private Dictionary<string, bool> Read()
	{
		try
		{
			if (!File.Exists(_path))
				return new Dictionary<string, bool>(StringComparer.Ordinal);

			using var stream = File.OpenRead(_path);
			var stored = JsonSerializer.Deserialize<Dictionary<string, bool>>(stream);
			var state = new Dictionary<string, bool>(StringComparer.Ordinal);
			if (stored is not null)
			{
				foreach (var (key, isExpanded) in stored)
				{
					if (!string.IsNullOrWhiteSpace(key))
						state[key] = isExpanded;
				}
			}

			return state;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			// A broken file only reopens the pages' groups, it must not break the app
			Debug.WriteLine($"Expansion: cannot read {_path}: {ex.Message}");
			return new Dictionary<string, bool>(StringComparer.Ordinal);
		}
	}

	private void Write(int version)
	{
		string json;
		lock (_lock)
		{
			// Only the newest state needs to reach the disk
			if (version != _version)
				return;

			json = JsonSerializer.Serialize(new SortedDictionary<string, bool>(State, StringComparer.Ordinal));
		}

		try
		{
			var directory = IOPath.GetDirectoryName(_path);
			if (!string.IsNullOrEmpty(directory))
				Directory.CreateDirectory(directory);

			// Temp file + swap, like the settings: a crash mid-write can't leave a broken file
			var tempPath = _path + ".tmp";
			File.WriteAllText(tempPath, json);
			File.Move(tempPath, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Debug.WriteLine($"Expansion: cannot write {_path}: {ex.Message}");
		}
	}
}
