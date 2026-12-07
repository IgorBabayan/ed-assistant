using System.Diagnostics;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;

namespace ED.Assistant.Application.Speech;

/// <summary>
/// Speaks queued announcements one at a time with the engine chosen in Settings → Voice.
/// Costs nothing until the first <see cref="Say"/>: no thread, no settings read, and nothing at all
/// when no text-to-speech plugin is running.
/// </summary>
public sealed class SpeechService : ISpeechService, IDisposable
{
	// A broken engine that never finishes must not silence every later announcement
	private static readonly TimeSpan MaxUtterance = TimeSpan.FromMinutes(1);

	private readonly Func<VoiceSettings> _loadSettings;
	private readonly ISettingsStorage? _storage;
	private readonly SpeechQueue _queue = new();
	private readonly Lock _lock = new();
	private readonly SemaphoreSlim _signal = new(0);
	// Engines speak one utterance at a time: queued speech and "Test voice" never overlap
	private readonly SemaphoreSlim _speakGate = new(1, 1);
	private readonly CancellationTokenSource _lifetime = new();
	private readonly IPluginRuntime? _runtime;

	private IReadOnlyList<ITextToSpeechEngine> _engines;
	private VoiceSettings? _settings;
	// The engine of the utterance being spoken, so unloading its plugin stops it at once
	private ITextToSpeechEngine? _speakingEngine;
	private CancellationTokenSource? _current;
	private SpeechPriority _currentPriority;
	private string? _currentText;
	// The last announcement started, for the "repeat" hotkey
	private string? _lastText;
	private Task? _worker;

	public SpeechService(IReadOnlyList<ITextToSpeechEngine> engines, ISettingsStorage storage, IPathFinder pathFinder)
		: this(engines, () => storage.Load(pathFinder.GetConfigPath()).Voice)
	{
		_storage = storage;
		_storage.SettingsSaved += OnSettingsSaved;
	}

	/// <summary>Speaks with the engines of the running plugins, following plugins loaded and unloaded later.</summary>
	public SpeechService(IPluginRuntime runtime, ISettingsStorage storage, IPathFinder pathFinder)
		: this(runtime.GetServices<ITextToSpeechEngine>(), storage, pathFinder)
	{
		_runtime = runtime;
		_runtime.Changed += OnPluginsChanged;
	}

	internal SpeechService(IReadOnlyList<ITextToSpeechEngine> engines, Func<VoiceSettings?> loadSettings)
	{
		_engines = engines;
		_loadSettings = () =>
		{
			try
			{
				return loadSettings() ?? new VoiceSettings();
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Can't read voice settings: {ex.Message}");
				return new VoiceSettings();
			}
		};
	}

	/// <summary>Every engine the running plugins registered, available or not.</summary>
	public IReadOnlyList<ITextToSpeechEngine> Engines => Volatile.Read(ref _engines);

	/// <summary>
	/// Replaces the engines (a text-to-speech plugin was loaded or unloaded). An utterance spoken by an engine that is
	/// gone is stopped at once: its plugin is about to dispose it.
	/// </summary>
	public void SetEngines(IReadOnlyList<ITextToSpeechEngine> engines)
	{
		ArgumentNullException.ThrowIfNull(engines);
		Volatile.Write(ref _engines, engines);

		lock (_lock)
		{
			if (_speakingEngine is { } speaking && !engines.Contains(speaking))
				_current?.Cancel();
		}
	}

	public bool IsEnabled => Engines.Count > 0 && Settings.Enabled && SelectEngine(Engines, Settings.EngineId) is not null;

	/// <summary>The saved voice settings (announcement templates included), read once and kept up to date on save.</summary>
	public VoiceSettings CurrentSettings => Settings;

	private VoiceSettings Settings
	{
		get
		{
			if (Volatile.Read(ref _settings) is { } settings)
				return settings;

			var loaded = _loadSettings();
			return Interlocked.CompareExchange(ref _settings, loaded, null) ?? loaded;
		}
	}

	public void Say(string text, SpeechPriority priority = SpeechPriority.Normal)
	{
		// Cheapest checks first: most installs have no engine at all
		if (Engines.Count == 0 || string.IsNullOrWhiteSpace(text) || _lifetime.IsCancellationRequested)
			return;

		if (!Settings.Enabled)
			return;

		lock (_lock)
		{
			// Already being spoken: saying it again right after adds nothing
			if (string.Equals(_currentText, SpeechQueue.Normalize(text), StringComparison.OrdinalIgnoreCase))
				return;

			if (!_queue.Enqueue(text, priority))
				return;

			if (priority == SpeechPriority.High && _current is not null && _currentPriority < SpeechPriority.High)
				_current.Cancel();

			_worker ??= Task.Run(RunAsync);
		}

		_signal.Release();
	}

	/// <summary>The last announcement started; null before the first one.</summary>
	public string? LastAnnouncement
	{
		get
		{
			lock (_lock)
				return _lastText;
		}
	}

	/// <summary>
	/// Says the last announcement again (the "repeat" hotkey), ahead of anything queued; one
	/// being said right now starts over. Nothing when there has been none or voice is off.
	/// </summary>
	public void RepeatLast()
	{
		if (Engines.Count == 0 || _lifetime.IsCancellationRequested || !Settings.Enabled)
			return;

		lock (_lock)
		{
			if (_lastText is not { } text || !_queue.Enqueue(text, SpeechPriority.High))
				return;

			if (_current is not null && _currentPriority < SpeechPriority.High)
				_current.Cancel();

			_worker ??= Task.Run(RunAsync);
		}

		_signal.Release();
	}

	public void StopAll()
	{
		lock (_lock)
		{
			_queue.Clear();
			_current?.Cancel();
		}
	}

	/// <summary>Settings → Voice → Test: speaks with unsaved options, interrupting the queue.</summary>
	public async Task TestAsync(ITextToSpeechEngine engine, string text, SpeechOptions options,
		CancellationToken cancellationToken = default)
	{
		ArgumentNullException.ThrowIfNull(engine);
		StopAll();

		await _speakGate.WaitAsync(cancellationToken);
		try
		{
			using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
			timeout.CancelAfter(MaxUtterance);
			await engine.SpeakAsync(text, options.Normalize(), timeout.Token);
		}
		finally
		{
			_speakGate.Release();
		}
	}

	/// <summary>Applies saved settings without a restart (also used by tests).</summary>
	internal void Apply(VoiceSettings? settings)
	{
		var value = settings ?? new VoiceSettings();
		Volatile.Write(ref _settings, value);

		if (!value.Enabled)
			StopAll();
	}

	/// <summary>
	/// The engine saved in settings if it is available, otherwise the first one that is available and ready
	/// (one still waiting for setup, like a neural engine without a voice model, would only stay silent).
	/// </summary>
	internal static ITextToSpeechEngine? SelectEngine(IReadOnlyList<ITextToSpeechEngine> engines, string? engineId)
	{
		ITextToSpeechEngine? first = null;
		foreach (var engine in engines)
		{
			if (!IsAvailable(engine))
				continue;

			if (engineId is not null && string.Equals(engine.Id, engineId, StringComparison.Ordinal))
				return engine;

			if (first is null && IsReady(engine))
				first = engine;
		}

		return first;
	}

	internal static bool IsReady(ITextToSpeechEngine engine)
	{
		try
		{
			return engine.IsReady;
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Text-to-speech engine {engine.GetType().FullName} failed its readiness check: {ex}");
			return false;
		}
	}

	internal static bool IsAvailable(ITextToSpeechEngine engine)
	{
		try
		{
			return engine.IsAvailable;
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Text-to-speech engine {engine.GetType().FullName} failed its availability check: {ex}");
			return false;
		}
	}

	public void Dispose()
	{
		if (_storage is not null)
			_storage.SettingsSaved -= OnSettingsSaved;
		if (_runtime is not null)
			_runtime.Changed -= OnPluginsChanged;

		_lifetime.Cancel();
		StopAll();
	}

	private void OnSettingsSaved(AppSettings settings) => Apply(settings.Voice);

	private void OnPluginsChanged(object? sender, EventArgs e) => SetEngines(_runtime!.GetServices<ITextToSpeechEngine>());

	private async Task RunAsync()
	{
		var lifetime = _lifetime.Token;
		try
		{
			while (true)
			{
				await _signal.WaitAsync(lifetime).ConfigureAwait(false);

				SpeechItem item;
				CancellationTokenSource utterance;
				lock (_lock)
				{
					// Cleared by StopAll, or merged into a waiting duplicate
					if (!_queue.TryDequeue(out item))
						continue;

					utterance = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
					utterance.CancelAfter(MaxUtterance);
					_current = utterance;
					_currentPriority = item.Priority;
					_currentText = item.Text;
					_lastText = item.Text;
				}

				try
				{
					await SpeakAsync(item.Text, utterance.Token).ConfigureAwait(false);
				}
				catch (OperationCanceledException) when (!lifetime.IsCancellationRequested)
				{
					// Interrupted by StopAll, a more important announcement or the time limit
				}
				catch (Exception ex) when (ex is not OperationCanceledException)
				{
					// One failing utterance must not stop the voice
					Trace.WriteLine($"Speaking '{item.Text}' failed: {ex}");
				}
				finally
				{
					lock (_lock)
					{
						_current = null;
						_currentText = null;
					}

					utterance.Dispose();
				}
			}
		}
		catch (OperationCanceledException)
		{
			// App shutdown
		}
	}

	private async Task SpeakAsync(string text, CancellationToken cancellationToken)
	{
		var settings = Settings;
		if (!settings.Enabled || SelectEngine(Engines, settings.EngineId) is not { } engine)
			return;

		await _speakGate.WaitAsync(cancellationToken).ConfigureAwait(false);
		try
		{
			lock (_lock)
				_speakingEngine = engine;

			// Unloaded between the choice and now: its utterance would be cancelled anyway
			if (!Engines.Contains(engine))
				return;

			await engine.SpeakAsync(text, settings.ToOptions(), cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			lock (_lock)
				_speakingEngine = null;

			_speakGate.Release();
		}
	}
}
