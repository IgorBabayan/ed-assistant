using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ED.Assistant.Application.Path;

namespace ED.Assistant.Application.Navigation;

/// <summary>
/// <see cref="ISidebarStateStore"/> in "sidebar.json" next to the settings file, apart from the settings so
/// opening a group never races the Settings dialog writing its file. Read once; writes run in the background
/// one after another, and a write already superseded is skipped, so the UI thread never waits for the disk.
/// </summary>
internal sealed class SidebarStateStore : ISidebarStateStore
{
	internal const string FileName = "sidebar.json";

	private readonly string _path;
	private readonly Lock _lock = new();
	private SidebarState? _state;
	private Task _saving = Task.CompletedTask;

	public SidebarStateStore(IPathFinder pathFinder)
		: this(IOPath.Combine(IOPath.GetDirectoryName(pathFinder.GetConfigPath()) ?? string.Empty, FileName)) { }

	internal SidebarStateStore(string path) => _path = path;

	/// <summary>The pending writes; completes when the last change is on disk.</summary>
	internal Task Saving
	{
		get
		{
			lock (_lock)
				return _saving;
		}
	}

	public SidebarState Load()
	{
		lock (_lock)
			return _state ??= Read();
	}

	public void Save(SidebarState state)
	{
		ArgumentNullException.ThrowIfNull(state);

		lock (_lock)
		{
			if (ReferenceEquals(state, _state))
				return;

			_state = state;
			_saving = _saving.ContinueWith(_ => Write(state), CancellationToken.None,
				TaskContinuationOptions.None, TaskScheduler.Default);
		}
	}

	private SidebarState Read()
	{
		try
		{
			if (!File.Exists(_path))
				return new SidebarState();

			using var stream = File.OpenRead(_path);
			return (JsonSerializer.Deserialize<SidebarState>(stream) ?? new SidebarState()).Normalize();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			// A broken file only forgets the favorites and open groups, it must not break the app
			Debug.WriteLine($"Sidebar: cannot read {_path}: {ex.Message}");
			return new SidebarState();
		}
	}

	private void Write(SidebarState state)
	{
		// Only the newest state needs to reach the disk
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
			Debug.WriteLine($"Sidebar: cannot write {_path}: {ex.Message}");
		}
	}
}
