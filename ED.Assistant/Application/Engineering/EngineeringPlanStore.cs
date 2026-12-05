using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ED.Assistant.Application.Path;
using ED.Assistant.Domain.Engineering;

namespace ED.Assistant.Application.Engineering;

/// <summary>
/// <see cref="IEngineeringPlanStore"/> in "engineering.json" next to the settings file. Read once
/// on first use; every change is written in the background, one write after another, so the UI
/// thread never waits for the disk (as <see cref="Favorites.FavoritesStore"/>).
/// </summary>
internal sealed class EngineeringPlanStore : IEngineeringPlanStore
{
	internal const string FileName = "engineering.json";

	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		WriteIndented = true,
		DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
	};

	private readonly string _path;
	private readonly Lock _lock = new();
	private EngineeringGoal[]? _goals;
	private Task _saving = Task.CompletedTask;

	public event EventHandler? Changed;

	public EngineeringPlanStore(IPathFinder pathFinder)
		: this(IOPath.Combine(IOPath.GetDirectoryName(pathFinder.GetConfigPath()) ?? string.Empty, FileName)) { }

	internal EngineeringPlanStore(string path) => _path = path;

	/// <summary>The pending writes; completes when the last change is on disk.</summary>
	internal Task Saving
	{
		get
		{
			lock (_lock)
				return _saving;
		}
	}

	public IReadOnlyList<EngineeringGoal> Load()
	{
		lock (_lock)
			return _goals ??= Read();
	}

	public void Save(IReadOnlyList<EngineeringGoal> goals)
	{
		ArgumentNullException.ThrowIfNull(goals);

		lock (_lock)
		{
			var snapshot = goals.ToArray();
			_goals = snapshot;
			_saving = _saving.ContinueWith(_ => Write(snapshot), CancellationToken.None,
				TaskContinuationOptions.None, TaskScheduler.Default);
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	private EngineeringGoal[] Read()
	{
		try
		{
			if (!File.Exists(_path))
				return [];

			using var stream = File.OpenRead(_path);
			var goals = JsonSerializer.Deserialize<EngineeringGoal[]>(stream, JsonOptions) ?? [];
			// A line needs a blueprint grade or an experimental, and at least one roll
			return goals
				.Where(g => g is not null && (g.Experimental is not null || (g.Blueprint is not null && g.Grade > 0)))
				.Select(g => g.Rolls < 1 ? g with { Rolls = 1 } : g)
				.ToArray();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			// A broken file only loses the list, it must not break the page
			Debug.WriteLine($"Engineering: cannot read {_path}: {ex.Message}");
			return [];
		}
	}

	private void Write(EngineeringGoal[] goals)
	{
		try
		{
			var directory = IOPath.GetDirectoryName(_path);
			if (!string.IsNullOrEmpty(directory))
				Directory.CreateDirectory(directory);

			// Temp file + swap, like the settings: a crash mid-write can't leave a broken file
			var tempPath = _path + ".tmp";
			File.WriteAllText(tempPath, JsonSerializer.Serialize(goals, JsonOptions));
			File.Move(tempPath, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Debug.WriteLine($"Engineering: cannot write {_path}: {ex.Message}");
		}
	}
}
