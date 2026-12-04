using System.Diagnostics;
using ED.Assistant.Application.Speech;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;

namespace ED.Assistant.Presentation.ViewModels.Settings;

public sealed record SpeechEngineOption(ITextToSpeechEngine Engine)
{
	public string Name => Engine.Name;

	// Shown as is by the app's combo box items
	public override string ToString() => Name;
}

/// <param name="Id">Null for the engine's default voice.</param>
public sealed record SpeechVoiceOption(string? Id, string Name)
{
	// Shown as is by the app's combo box items
	public override string ToString() => Name;
}

/// <summary>
/// Settings → Voice: which text-to-speech engine (from the installed plugins), voice, speed and volume
/// to use, with a button to hear the choice before saving. Saved with the Settings dialog.
/// </summary>
public sealed partial class VoiceSettingsViewModel : ObservableObject, IDisposable
{
	internal const string TestPhrase = "Commander, voice check. Undiscovered system ahead.";

	private static readonly SpeechVoiceOption DefaultVoice = new(null, "System default");

	private readonly SpeechService _speech;
	private IReadOnlyList<SpeechEngineOption>? _engines;
	private CancellationTokenSource? _voicesLoad;
	private CancellationTokenSource? _test;
	// The voice to save: the user's pick, or the saved one while the engine's voices are still loading
	private string? _wantedVoiceId;
	private bool _applyingSettings;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Summary))]
	public partial bool IsEnabled { get; set; } = true;

	[ObservableProperty]
	[NotifyCanExecuteChangedFor(nameof(TestCommand), nameof(TestTemplateCommand))]
	[NotifyPropertyChangedFor(nameof(Summary))]
	public partial SpeechEngineOption? SelectedEngine { get; set; }

	[ObservableProperty]
	public partial SpeechVoiceOption? SelectedVoice { get; set; }

	/// <summary>-10…10, see <see cref="SpeechOptions.Rate"/>.</summary>
	[ObservableProperty]
	public partial double Rate { get; set; }

	/// <summary>0…100.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Summary))]
	public partial double Volume { get; set; } = SpeechOptions.MaxVolume;

	/// <summary>One line for the Voice card of the General page: "Announcements ON · Windows Text-to-Speech · Vol 100".</summary>
	public string Summary => !HasEngines
		? "No text-to-speech engine installed"
		: $"Announcements {(IsEnabled ? "ON" : "OFF")} · {SelectedEngine?.Name ?? "No engine"} · Vol {Math.Round(Volume):0}";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasStatus))]
	public partial string? StatusText { get; private set; }

	public bool HasStatus => !string.IsNullOrEmpty(StatusText);

	public ObservableCollection<SpeechVoiceOption> Voices { get; } = [DefaultVoice];

	/// <summary>Engines that can speak on this machine, checked once per app run.</summary>
	public IReadOnlyList<SpeechEngineOption> Engines => _engines ??= _speech.Engines
		.Where(SpeechService.IsAvailable)
		.Select(e => new SpeechEngineOption(e))
		.ToList();

	public bool HasEngines => Engines.Count > 0;

	/// <summary>Wording of the announcements spoken in game (samples, undiscovered systems, first footfalls).</summary>
	public IReadOnlyList<VoiceTemplateViewModel> Templates { get; } =
		[.. VoiceTemplates.All.Select(t => new VoiceTemplateViewModel(t))];

	/// <summary>Listing the selected engine's voices (completes when they are shown).</summary>
	internal Task VoicesLoading { get; private set; } = Task.CompletedTask;

	public double MinRate => SpeechOptions.MinRate;
	public double MaxRate => SpeechOptions.MaxRate;
	public double MinVolume => SpeechOptions.MinVolume;
	public double MaxVolume => SpeechOptions.MaxVolume;

	public VoiceSettingsViewModel(SpeechService speech) => _speech = speech;

	/// <summary>Called each time Settings opens.</summary>
	public void Load(VoiceSettings? settings)
	{
		settings ??= new VoiceSettings();
		StopTest();
		StatusText = null;

		IsEnabled = settings.Enabled;
		Rate = Math.Clamp(settings.Rate, SpeechOptions.MinRate, SpeechOptions.MaxRate);
		Volume = Math.Clamp(settings.Volume, SpeechOptions.MinVolume, SpeechOptions.MaxVolume);
		_wantedVoiceId = settings.VoiceId;

		foreach (var template in Templates)
		{
			template.Text = VoiceTemplates.TextOf(settings, template.Key);
			template.IsEnabled = !VoiceTemplates.IsMuted(settings, template.Key);
		}

		var engine = Engines.FirstOrDefault(e => string.Equals(e.Engine.Id, settings.EngineId, StringComparison.Ordinal))
		             ?? Engines.FirstOrDefault();

		_applyingSettings = true;
		try
		{
			// Listed again on every opening: voices installed since (e.g. a neural voice model) show up
			// without a restart. Off the UI thread, and the saved voice stays selected meanwhile.
			if (ReferenceEquals(engine, SelectedEngine))
				VoicesLoading = LoadVoicesAsync(engine);
			else
				SelectedEngine = engine; // loads its voices, then selects the saved one
		}
		finally
		{
			_applyingSettings = false;
		}
	}

	public VoiceSettings Build() => new()
	{
		Enabled = IsEnabled,
		EngineId = SelectedEngine?.Engine.Id,
		VoiceId = _wantedVoiceId,
		Rate = (int)Math.Round(Rate),
		Volume = (int)Math.Round(Volume),
		// Only reworded announcements are stored: a default improved by an update reaches everyone else
		Templates = Templates.Any(t => !t.IsDefault)
			? Templates.Where(t => !t.IsDefault).ToDictionary(t => t.Key, t => t.Text.Trim())
			: null,
		MutedAnnouncements = Templates.Any(t => !t.IsEnabled)
			? Templates.Where(t => !t.IsEnabled).Select(t => t.Key).ToList()
			: null
	};

	public void Dispose()
	{
		StopTest();
		_voicesLoad?.Cancel();
		_voicesLoad?.Dispose();
	}

	partial void OnSelectedEngineChanged(SpeechEngineOption? value)
	{
		// Voice ids belong to one engine: another engine starts with its default voice
		if (!_applyingSettings)
			_wantedVoiceId = null;

		StopTest();
		VoicesLoading = LoadVoicesAsync(value);
	}

	partial void OnSelectedVoiceChanged(SpeechVoiceOption? value)
	{
		// The ComboBox clears its selection while the list is rebuilt: keep what the user picked
		if (value is not null)
			_wantedVoiceId = value.Id;
	}

	private bool CanTest() => SelectedEngine is not null;

	[RelayCommand(CanExecute = nameof(CanTest))]
	private Task Test() => SpeakTestAsync(TestPhrase);

	private bool CanTestTemplate(VoiceTemplateViewModel? template) => SelectedEngine is not null;

	/// <summary>Says a template with example values, with the choices above (even before saving).</summary>
	[RelayCommand(CanExecute = nameof(CanTestTemplate))]
	private Task TestTemplate(VoiceTemplateViewModel? template) =>
		template is null || template.IsSilent ? Task.CompletedTask : SpeakTestAsync(template.Preview);

	private async Task SpeakTestAsync(string text)
	{
		if (SelectedEngine is not { } engine)
			return;

		StopTest();
		var cancellation = _test = new CancellationTokenSource();
		StatusText = null;
		try
		{
			var options = Build().ToOptions();
			await _speech.TestAsync(engine.Engine, text, options, cancellation.Token);
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Voice test with {engine.Name} failed: {ex}");
			StatusText = $"{engine.Name} failed: {ex.Message}";
		}
	}

	private void StopTest()
	{
		_test?.Cancel();
		_test?.Dispose();
		_test = null;
	}

	private async Task LoadVoicesAsync(SpeechEngineOption? engine)
	{
		_voicesLoad?.Cancel();
		_voicesLoad?.Dispose();
		var cancellation = _voicesLoad = new CancellationTokenSource();

		var wanted = _wantedVoiceId;
		Voices.Clear();
		Voices.Add(DefaultVoice);
		_wantedVoiceId = wanted;
		SelectVoice();

		if (engine is null)
			return;

		try
		{
			// Off the UI thread: listing voices may start a process or walk the registry
			var voices = await Task.Run(() => engine.Engine.GetVoicesAsync(cancellation.Token), cancellation.Token);
			if (cancellation.IsCancellationRequested)
				return;

			foreach (var voice in voices.OrderBy(v => v.DisplayName, StringComparer.CurrentCultureIgnoreCase))
				Voices.Add(new SpeechVoiceOption(voice.Id, voice.DisplayName));

			// A saved voice that was uninstalled falls back to the default instead of failing every announcement
			_wantedVoiceId = voices.Any(v => string.Equals(v.Id, wanted, StringComparison.Ordinal)) ? wanted : null;
			SelectVoice();
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Listing voices of {engine.Name} failed: {ex}");
			StatusText = $"Couldn't list the voices of {engine.Name}: {ex.Message}";
		}
	}

	private void SelectVoice()
	{
		var wanted = _wantedVoiceId;
		SelectedVoice = Voices.FirstOrDefault(v => string.Equals(v.Id, wanted, StringComparison.Ordinal)) ?? DefaultVoice;
		// Not found yet (voices still loading): keep the saved choice for when they arrive
		_wantedVoiceId = wanted;
	}
}
