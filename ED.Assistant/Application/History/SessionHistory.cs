using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ED.Assistant.Application.Path;
using ED.Assistant.Domain.Session;

namespace ED.Assistant.Application.History;

public interface ISessionHistory
{
	/// <summary>Every ended session recorded, newest first.</summary>
	IReadOnlyList<SessionStats> Sessions { get; }

	/// <summary>Raised (on the journal thread) when a session was added or changed.</summary>
	event EventHandler? Changed;
}

/// <summary>
/// Keeps every ended game session in "sessions.json" next to the settings, so the history outlives
/// the few days of journals the app reads. Sessions come from the journal state as they end (a
/// Shutdown, or the next login after a crash) and are keyed by their login time, so reading the same
/// journals again changes nothing. Every journal batch costs two reference comparisons; the file is
/// read once and written in the background, only when a session was added.
/// </summary>
internal sealed class SessionHistory : ISessionHistory, IDisposable
{
	internal const string FileName = "sessions.json";

	/// <summary>The oldest sessions beyond this are dropped: years of play, a few hundred kB.</summary>
	internal const int MaxSessions = 2000;

	/// <summary>Logins shorter than this (a menu visit, a crash at load) aren't sessions worth keeping.</summary>
	internal static readonly TimeSpan MinimumDuration = TimeSpan.FromMinutes(1);

	private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

	private readonly IJournalStateStore _stateStore;
	private readonly string _path;
	private readonly Lock _lock = new();
	private List<SessionStats>? _sessions;
	private IReadOnlyList<SessionStats> _view = [];
	private IReadOnlyList<SessionStats>? _lastPast;
	private SessionStats? _lastEnded;
	private Task _saving = Task.CompletedTask;

	public SessionHistory(IJournalStateStore stateStore, IPathFinder pathFinder)
		: this(stateStore, IOPath.Combine(IOPath.GetDirectoryName(pathFinder.GetConfigPath()) ?? string.Empty, FileName)) { }

	internal SessionHistory(IJournalStateStore stateStore, string path)
	{
		_stateStore = stateStore;
		_path = path;
		_stateStore.StateChanged += OnStateChanged;
		// The journals already read may hold ended sessions
		Record(_stateStore.CurrentState);
	}

	public IReadOnlyList<SessionStats> Sessions
	{
		get
		{
			lock (_lock)
			{
				EnsureLoaded();
				return _view;
			}
		}
	}

	public event EventHandler? Changed;

	/// <summary>The pending writes; completes when the last change is on disk.</summary>
	internal Task Saving
	{
		get
		{
			lock (_lock)
				return _saving;
		}
	}

	public void Dispose() => _stateStore.StateChanged -= OnStateChanged;

	private void OnStateChanged(object? sender, JournalState state) => Record(state);

	/// <summary>Adds the sessions of <paramref name="state"/> that ended. Internal for the tests.</summary>
	internal void Record(JournalState state)
	{
		var past = state.PastSessions;
		var ended = state.Session is { End: not null } session ? session : null;

		lock (_lock)
		{
			// Every batch: nothing new unless a session ended
			if (ReferenceEquals(past, _lastPast) && ReferenceEquals(ended, _lastEnded))
				return;
			_lastPast = past;
			_lastEnded = ended;

			EnsureLoaded();
			var changed = false;
			foreach (var item in past)
				changed |= Upsert(item);
			if (ended is not null)
				changed |= Upsert(ended);
			if (!changed)
				return;

			_sessions!.Sort((a, b) => b.Start.CompareTo(a.Start));
			if (_sessions.Count > MaxSessions)
				_sessions.RemoveRange(MaxSessions, _sessions.Count - MaxSessions);

			_view = [.. _sessions];
			var snapshot = _view;
			_saving = _saving.ContinueWith(_ => Write(snapshot), CancellationToken.None,
				TaskContinuationOptions.None, TaskScheduler.Default);
		}

		Changed?.Invoke(this, EventArgs.Empty);
	}

	/// <summary>Adds or replaces the session with the same login time; true when something changed.</summary>
	private bool Upsert(SessionStats session)
	{
		if (session.End is not { } end || end - session.Start < MinimumDuration)
			return false;

		var index = _sessions!.FindIndex(s => s.Start == session.Start);
		if (index < 0)
		{
			_sessions.Add(session);
			return true;
		}

		if (_sessions[index] == session)
			return false;
		_sessions[index] = session;
		return true;
	}

	/// <summary>Reads the file once. Inside the lock.</summary>
	private void EnsureLoaded()
	{
		if (_sessions is not null)
			return;

		_sessions = Read();
		_sessions.Sort((a, b) => b.Start.CompareTo(a.Start));
		_view = [.. _sessions];
	}

	private List<SessionStats> Read()
	{
		try
		{
			if (!File.Exists(_path))
				return [];

			using var stream = File.OpenRead(_path);
			return JsonSerializer.Deserialize<List<SessionStats>>(stream, Options) ?? [];
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
		{
			// A broken file only loses the history, it must not break the app
			Debug.WriteLine($"Sessions: cannot read {_path}: {ex.Message}");
			return [];
		}
	}

	private void Write(IReadOnlyList<SessionStats> sessions)
	{
		// Several sessions read at once: only the newest list needs to reach the disk
		lock (_lock)
		{
			if (!ReferenceEquals(sessions, _view))
				return;
		}

		try
		{
			var directory = IOPath.GetDirectoryName(_path);
			if (!string.IsNullOrEmpty(directory))
				Directory.CreateDirectory(directory);

			// Temp file + swap: a crash mid-write can't leave a broken file
			var tempPath = _path + ".tmp";
			File.WriteAllText(tempPath, JsonSerializer.Serialize(sessions, Options));
			File.Move(tempPath, _path, overwrite: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Debug.WriteLine($"Sessions: cannot write {_path}: {ex.Message}");
		}
	}
}
