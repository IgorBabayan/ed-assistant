using System.ComponentModel;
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

/// <summary>Which announcements the list of Settings → Voice shows.</summary>
public enum AnnouncementFilter
{
	All,
	Enabled,
	Disabled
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
	// The engine list _engines was built from: a plugin loaded or unloaded since replaces it
	private IReadOnlyList<ITextToSpeechEngine>? _enginesSource;
	private CancellationTokenSource? _voicesLoad;
	private CancellationTokenSource? _test;
	// The voice to save: the user's pick, or the saved one while the engine's voices are still loading
	private string? _wantedVoiceId;
	private bool _applyingSettings;
	// Set while Load copies the saved settings into the rows: the list is filtered once at the end
	private bool _loadingTemplates;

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

	/// <summary>Engines that can speak on this machine, checked once per set of running text-to-speech plugins.</summary>
	public IReadOnlyList<SpeechEngineOption> Engines
	{
		get
		{
			var source = _speech.Engines;
			if (_engines is null || !ReferenceEquals(source, _enginesSource))
			{
				_enginesSource = source;
				_engines = source
					.Where(SpeechService.IsAvailable)
					.Select(e => new SpeechEngineOption(e))
					.ToList();
			}

			return _engines;
		}
	}

	public bool HasEngines => Engines.Count > 0;

	/// <summary>Wording of the announcements spoken in game (samples, undiscovered systems, first footfalls).</summary>
	public IReadOnlyList<VoiceTemplateViewModel> Templates { get; }

	/// <summary>The announcement list: <see cref="Templates"/> by category, in the category order.</summary>
	public IReadOnlyList<VoiceTemplateGroupViewModel> Groups { get; }

	/// <summary>Filters the list by name, description, category or wording.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSearchText))]
	public partial string SearchText { get; set; } = string.Empty;

	public bool HasSearchText => !string.IsNullOrEmpty(SearchText);

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsAllFilter), nameof(IsEnabledFilter), nameof(IsDisabledFilter))]
	public partial AnnouncementFilter Filter { get; set; }

	public bool IsAllFilter => Filter == AnnouncementFilter.All;
	public bool IsEnabledFilter => Filter == AnnouncementFilter.Enabled;
	public bool IsDisabledFilter => Filter == AnnouncementFilter.Disabled;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(DisabledCount), nameof(EnabledFilterText), nameof(DisabledFilterText))]
	public partial int EnabledCount { get; private set; }

	public int DisabledCount => Templates.Count - EnabledCount;

	public string AllFilterText => $"All {Templates.Count}";
	public string EnabledFilterText => $"On {EnabledCount}";
	public string DisabledFilterText => $"Off {DisabledCount}";

	/// <summary>False when the search and the filter hide every announcement.</summary>
	[ObservableProperty]
	public partial bool HasMatches { get; private set; } = true;

	/// <summary>The announcement shown in the editor.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSelectedTemplate))]
	public partial VoiceTemplateViewModel? SelectedTemplate { get; set; }

	public bool HasSelectedTemplate => SelectedTemplate is not null;

	/// <summary>Listing the selected engine's voices (completes when they are shown).</summary>
	internal Task VoicesLoading { get; private set; } = Task.CompletedTask;

	public double MinRate => SpeechOptions.MinRate;
	public double MaxRate => SpeechOptions.MaxRate;
	public double MinVolume => SpeechOptions.MinVolume;
	public double MaxVolume => SpeechOptions.MaxVolume;

	public VoiceSettingsViewModel(SpeechService speech)
	{
		_speech = speech;
		Templates = [.. VoiceTemplates.All.Select(t => new VoiceTemplateViewModel(t))];
		Groups =
		[
			.. Templates
				.GroupBy(t => t.Category)
				.OrderBy(g => g.Key)
				.Select(g => new VoiceTemplateGroupViewModel(g.Key, [.. g]))
		];

		foreach (var template in Templates)
			template.PropertyChanged += OnTemplateChanged;

		EnabledCount = Templates.Count;
		SelectedTemplate = Templates.FirstOrDefault();
	}

	/// <summary>Called each time Settings opens.</summary>
	public void Load(VoiceSettings? settings)
	{
		settings ??= new VoiceSettings();
		StopTest();
		StatusText = null;

		// A text-to-speech plugin was installed, enabled or removed since the last opening: the list follows
		NotifyEnginesChanged();

		IsEnabled = settings.Enabled;
		Rate = Math.Clamp(settings.Rate, SpeechOptions.MinRate, SpeechOptions.MaxRate);
		Volume = Math.Clamp(settings.Volume, SpeechOptions.MinVolume, SpeechOptions.MaxVolume);
		_wantedVoiceId = settings.VoiceId;

		_loadingTemplates = true;
		try
		{
			foreach (var template in Templates)
			{
				template.Text = VoiceTemplates.TextOf(settings, template.Key);
				template.CaretIndex = template.Text.Length;
				template.IsEnabled = !VoiceTemplates.IsMuted(settings, template.Key);
			}

			// Each opening starts with the whole list
			SearchText = string.Empty;
			Filter = AnnouncementFilter.All;
		}
		finally
		{
			_loadingTemplates = false;
		}

		EnabledCount = CountEnabled();
		ApplyFilter();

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
		foreach (var template in Templates)
			template.PropertyChanged -= OnTemplateChanged;

		StopTest();
		_voicesLoad?.Cancel();
		_voicesLoad?.Dispose();
	}

	partial void OnSearchTextChanged(string value) => ApplyFilter();

	partial void OnFilterChanged(AnnouncementFilter value) => ApplyFilter();

	partial void OnSelectedTemplateChanged(VoiceTemplateViewModel? oldValue, VoiceTemplateViewModel? newValue)
	{
		if (oldValue is not null)
			oldValue.IsSelected = false;
		if (newValue is not null)
			newValue.IsSelected = true;
	}

	private void OnTemplateChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (_loadingTemplates || e.PropertyName != nameof(VoiceTemplateViewModel.IsEnabled))
			return;

		EnabledCount = CountEnabled();
		// Only the On / Off filters depend on the switch: the search result stays as it is
		if (Filter != AnnouncementFilter.All)
			ApplyFilter();
	}

	/// <summary>The All / On / Off buttons; the parameter is an <see cref="AnnouncementFilter"/> name.</summary>
	[RelayCommand]
	private void ShowFilter(string? filter) =>
		Filter = Enum.TryParse<AnnouncementFilter>(filter, ignoreCase: true, out var value) ? value : AnnouncementFilter.All;

	[RelayCommand]
	private void ClearSearch() => SearchText = string.Empty;

	[RelayCommand]
	private void SelectTemplate(VoiceTemplateViewModel? template)
	{
		if (template is not null)
			SelectedTemplate = template;
	}

	private int CountEnabled()
	{
		var enabled = 0;
		foreach (var template in Templates)
		{
			if (template.IsEnabled)
				enabled++;
		}

		return enabled;
	}

	/// <summary>
	/// Shows the rows matching the search and the filter. Rows are only hidden, never rebuilt, so typing in
	/// the search box creates no controls. A selection the filter hides moves to the first visible row.
	/// </summary>
	private void ApplyFilter()
	{
		if (_loadingTemplates)
			return;

		var query = SearchText.Trim();
		var filter = Filter;
		var any = false;

		foreach (var template in Templates)
		{
			var visible = filter switch
			{
				AnnouncementFilter.Enabled => template.IsEnabled,
				AnnouncementFilter.Disabled => !template.IsEnabled,
				_ => true
			} && template.Matches(query);

			template.IsVisible = visible;
			any |= visible;
		}

		foreach (var group in Groups)
			group.Refresh();

		HasMatches = any;

		// Nothing matches: the editor shows nothing rather than an announcement the list hides
		if (SelectedTemplate is not { IsVisible: true })
			SelectedTemplate = Templates.FirstOrDefault(t => t.IsVisible);
	}

	/// <summary>
	/// Called when another Settings page is shown: a text-to-speech plugin installed or removed on the Plugins page
	/// shows up here at once. Keeps the selection while its engine still runs.
	/// </summary>
	public void RefreshEngines()
	{
		if (!NotifyEnginesChanged())
			return;

		var selected = SelectedEngine is { } current
			? Engines.FirstOrDefault(e => ReferenceEquals(e.Engine, current.Engine))
			: null;

		_applyingSettings = true;
		try
		{
			SelectedEngine = selected ?? Engines.FirstOrDefault();
		}
		finally
		{
			_applyingSettings = false;
		}
	}

	private bool NotifyEnginesChanged()
	{
		if (ReferenceEquals(_speech.Engines, _enginesSource))
			return false;

		OnPropertyChanged(nameof(Engines));
		OnPropertyChanged(nameof(HasEngines));
		OnPropertyChanged(nameof(Summary));
		return true;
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
