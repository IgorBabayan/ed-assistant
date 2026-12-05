using ED.Assistant.Application.Dialog;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Application.Updates;
using ED.Assistant.Domain.Config;

namespace ED.Assistant.Presentation.ViewModels.Settings;

public partial class SettingsViewModel : BaseViewModel
{
	public const int GeneralTab = 0;
	public const int VoiceTab = 1;
	public const int PluginsTab = 2;

	private readonly IFolderPickerService _folderPickerService;
	private readonly ISettingsStorage _settingsStorage;
	private readonly IPathFinder _pathFinder;
	private readonly IUpdateService _updateService;

	[ObservableProperty]
	public partial string? LogFolder { get; set; } = string.Empty;

	[ObservableProperty]
	public partial bool EnableAutoWatch { get; set; }
	
	[ObservableProperty]
	public partial bool HideExcludedSignals { get; set; }

	[ObservableProperty]
	public partial bool HidePartialPredictions { get; set; }
	
	[ObservableProperty]
	public partial decimal? ReadLogsForDays { get; set; } = AppSettings.DefaultReadLogsForDays;

	[ObservableProperty]
	public partial bool AutoUpdate { get; set; }

	/// <summary>Settings → Plugins: installed plugins update in the background and apply on the next start.</summary>
	[ObservableProperty]
	public partial bool AutoUpdatePlugins { get; set; } = true;

	/// <summary>Page shown (General, Voice, Plugins); the plugin catalog is fetched the first time Plugins is shown.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsGeneralPage), nameof(IsVoicePage), nameof(IsPluginsPage),
		nameof(PageTitle), nameof(PageSubtitle))]
	public partial int SelectedTabIndex { get; set; }

	public bool IsVoicePage => SelectedTabIndex == VoiceTab;

	public bool IsPluginsPage => SelectedTabIndex == PluginsTab;

	/// <summary>Any other index shows General, so a page is always visible.</summary>
	public bool IsGeneralPage => !IsVoicePage && !IsPluginsPage;

	public string PageTitle => SelectedTabIndex switch
	{
		VoiceTab => "Voice Settings",
		PluginsTab => "Plugin Settings",
		_ => "General Settings"
	};

	public string PageSubtitle => SelectedTabIndex switch
	{
		VoiceTab => "Choose how ED Assistant speaks its announcements.",
		PluginsTab => "Install, update, enable and remove plugins.",
		_ => "Configure journal access, automation, voice, and plugins."
	};

	public bool IsUpdateSupported => _updateService.IsSupported;

	public string VersionInfo => _updateService.IsSupported
		? $"Current version: v{_updateService.CurrentVersion}"
		: "Auto-update is only available in release builds";

	public PluginsSettingsViewModel Plugins { get; }

	public VoiceSettingsViewModel Voice { get; }

	public HotkeysSettingsViewModel Hotkeys { get; }

	public BackupSettingsViewModel Backup { get; }

	/// <summary>Why Save didn't close the dialog.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasSaveError))]
	public partial string? SaveError { get; private set; }

	public bool HasSaveError => !string.IsNullOrEmpty(SaveError);

	public event Action<bool?>? CloseRequested;

	public SettingsViewModel(IPathFinder pathFinder, IFolderPickerService folderPickerService,
		ISettingsStorage settingsStorage, IUpdateService updateService,
		PluginsSettingsViewModel plugins, VoiceSettingsViewModel voice, HotkeysSettingsViewModel? hotkeys = null,
		BackupSettingsViewModel? backup = null)
	{
		_pathFinder = pathFinder;
		_folderPickerService = folderPickerService;
		_settingsStorage = settingsStorage;
		_updateService = updateService;
		Plugins = plugins;
		Voice = voice;
		Hotkeys = hotkeys ?? new HotkeysSettingsViewModel();
		Backup = backup ?? new BackupSettingsViewModel();
	}

	public async Task InitializeAsync(CancellationToken cancellationToken = default)
	{
		var settings = await _settingsStorage.LoadAsync(_pathFinder.GetConfigPath(), cancellationToken);
		LogFolder = string.IsNullOrWhiteSpace(settings.LogFolder) ? _pathFinder.GetPathToLogs() : settings.LogFolder;
		EnableAutoWatch = settings.IsAutoWatchEnable;
		HideExcludedSignals = settings.HideExcludedSignals;
		HidePartialPredictions = settings.HidePartialPredictions;
		ReadLogsForDays = settings.ReadLogsForDays;
		AutoUpdate = settings.AutoUpdate;
		AutoUpdatePlugins = settings.AutoUpdatePlugins;

		Plugins.Load(settings);
		Voice.Load(settings.Voice);
		Hotkeys.Load(settings.Hotkeys);
		SaveError = null;

		// Reopened on the plugins page: the catalog request goes out as on a tab change
		if (SelectedTabIndex == PluginsTab)
			Plugins.EnsureCatalog();
	}

	partial void OnSelectedTabIndexChanged(int value)
	{
		if (value == PluginsTab)
			Plugins.EnsureCatalog();
	}

	[RelayCommand]
	private async Task Save(CancellationToken cancellationToken = default)
	{
		// A hotkey that can't be saved keeps the dialog open, on the page that shows it
		if (Hotkeys.Validate() is { } error)
		{
			SaveError = error;
			SelectedTabIndex = GeneralTab;
			return;
		}

		SaveError = null;
		var path = _pathFinder.GetConfigPath();
		await _settingsStorage.SaveAsync(path, new AppSettings
		{ 
			LogFolder = LogFolder,
			IsAutoWatchEnable = EnableAutoWatch,
			HideExcludedSignals = HideExcludedSignals,
			HidePartialPredictions = HidePartialPredictions,
			ReadLogsForDays = ReadLogsForDays is { } days
				? (int)Math.Clamp(days, 0, int.MaxValue)
				: AppSettings.DefaultReadLogsForDays,
			AutoUpdate = AutoUpdate,
			AutoUpdatePlugins = AutoUpdatePlugins,
			Addons = Plugins.BuildStates(),
			Voice = Voice.Build(),
			Hotkeys = Hotkeys.Build()
		}, cancellationToken);

		CloseRequested?.Invoke(true);
	}

	[RelayCommand]
	private void Cancel() => CloseRequested?.Invoke(false);

	[RelayCommand]
	private void ShowGeneral() => SelectedTabIndex = GeneralTab;

	[RelayCommand]
	private void ShowVoice() => SelectedTabIndex = VoiceTab;

	[RelayCommand]
	private void ShowPlugins() => SelectedTabIndex = PluginsTab;

	[RelayCommand]
	private async Task OpenFolder(Window? owner)
	{
		var folder = await _folderPickerService.PickFolderAsync("Select Elite Dangerous log folder", owner);
		if (folder is not null)
		{
			LogFolder = folder;
		}
	}
}
