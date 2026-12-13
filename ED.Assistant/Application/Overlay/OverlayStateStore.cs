using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ED.Assistant.Application.Path;

namespace ED.Assistant.Application.Overlay;

/// <summary>
/// <see cref="IOverlayStateStore"/> in "overlay.json" next to the settings file, apart from the
/// settings so dragging the overlay never races the Settings dialog writing its file. Read once;
/// writes run in the background one after another, and a write already superseded is skipped.
/// </summary>
internal class OverlayStateStore : IOverlayStateStore
{
	internal const string FileName = "overlay.json";

	private readonly string _path;
	private readonly Lock _lock = new();
	private OverlayState? _state;
	private Task _saving = Task.CompletedTask;

	public OverlayStateStore(IPathFinder pathFinder)
		: this(PathFor(pathFinder, FileName)) { }

	/// <summary>A file next to the settings file.</summary>
	protected static string PathFor(IPathFinder pathFinder, string fileName) =>
		IOPath.Combine(IOPath.GetDirectoryName(pathFinder.GetConfigPath()) ?? string.Empty, fileName);

	internal OverlayStateStore(string path) => _path = path;

	/// <summary>The pending writes; completes when the last change is on disk.</summary>
	internal Task Saving
	{
		get
		{
			lock (_lock)
				return _saving;
		}
	}

	public OverlayState Load()
	{
		lock (_lock)
			return _state ??= Read();
	}

	public void Save(OverlayState state)
	{
		ArgumentNullException.ThrowIfNull(state);

		lock (_lock)
		{
			if (state == _state)
				return;

			_state = state;
			_saving = _saving.ContinueWith(_ => Write(state), CancellationToken.None,
				TaskContinuationOptions.None, TaskScheduler.Default);
		}
	}

	private OverlayState Read()
	{
		try
		{
			if (!File.Exists(_path))
				return new OverlayState();

			using var stream = File.OpenRead(_path);
			var state = JsonSerializer.Deserialize<OverlayState>(stream) ?? new OverlayState();
			return state with { Opacity = Math.Clamp(state.Opacity, OverlayState.MinOpacity, 1) };
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			// A broken file only forgets the overlay's place, it must not break the app
			Debug.WriteLine($"Overlay: cannot read {_path}: {ex.Message}");
			return new OverlayState();
		}
	}

	private void Write(OverlayState state)
	{
		// Dragging saves often: only the newest state needs to reach the disk
		lock (_lock)
		{
			if (!ReferenceEquals(state, _state))
				return;
		}

		try
		{
			var directory = IOPath.GetDirectoryName(_path);
			if (!string.IsNullOrEmpty(directory))
				Directory.CreateDirectory(directory);

			// Temp file + swap, like the settings: a crash mid-write can't leave a broken file
			var tempPath = _path + ".tmp";
			File.WriteAllText(tempPath, JsonSerializer.Serialize(state));
			File.Move(tempPath, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Debug.WriteLine($"Overlay: cannot write {_path}: {ex.Message}");
		}
	}
}
