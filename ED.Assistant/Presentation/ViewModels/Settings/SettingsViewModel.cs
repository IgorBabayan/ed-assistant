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
	public partial decimal? ReadLogsForDays { get; set; } = AppSettings.DefaultReadLogsForDays;

	[ObservableProperty]
	public partial DockPosition DockPosition { get; set; }
	
	[ObservableProperty]
	public partial bool AutoUpdate { get; set; }

	/// <summary>Bound to the tabs; the plugin catalog is fetched the first time Plugins is shown.</summary>
	[ObservableProperty]
	public partial int SelectedTabIndex { get; set; }

	public bool IsUpdateSupported => _updateService.IsSupported;

	public string VersionInfo => _updateService.IsSupported
		? $"Current version: v{_updateService.CurrentVersion}"
		: "Auto-update is only available in release builds";

	public IReadOnlyList<DockPosition> DockPositions { get; } = Enum.GetValues<DockPosition>();

	public PluginsSettingsViewModel Plugins { get; }

	public VoiceSettingsViewModel Voice { get; }

	public event Action<bool?>? CloseRequested;

	public SettingsViewModel(IPathFinder pathFinder, IFolderPickerService folderPickerService,
		ISettingsStorage settingsStorage, IUpdateService updateService,
		PluginsSettingsViewModel plugins, VoiceSettingsViewModel voice)
	{
		_pathFinder = pathFinder;
		_folderPickerService = folderPickerService;
		_settingsStorage = settingsStorage;
		_updateService = updateService;
		Plugins = plugins;
		Voice = voice;
	}

	public async Task InitializeAsync(CancellationToken cancellationToken = default)
	{
		var settings = await _settingsStorage.LoadAsync(_pathFinder.GetConfigPath(), cancellationToken);
		LogFolder = string.IsNullOrWhiteSpace(settings.LogFolder) ? _pathFinder.GetPathToLogs() : settings.LogFolder;
		EnableAutoWatch = settings.IsAutoWatchEnable;
		HideExcludedSignals = settings.HideExcludedSignals;
		ReadLogsForDays = settings.ReadLogsForDays;
		DockPosition = settings.DockPosition;
		AutoUpdate = settings.AutoUpdate;

		Plugins.Load(settings);
		Voice.Load(settings.Voice);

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
		var path = _pathFinder.GetConfigPath();
		await _settingsStorage.SaveAsync(path, new AppSettings
		{ 
			LogFolder = LogFolder,
			IsAutoWatchEnable = EnableAutoWatch,
			HideExcludedSignals = HideExcludedSignals,
			ReadLogsForDays = ReadLogsForDays is { } days
				? (int)Math.Clamp(days, 0, int.MaxValue)
				: AppSettings.DefaultReadLogsForDays,
			DockPosition = DockPosition,
			AutoUpdate = AutoUpdate,
			Addons = Plugins.BuildStates(),
			Voice = Voice.Build()
		}, cancellationToken);

		CloseRequested?.Invoke(true);
	}

	[RelayCommand]
	private void Cancel() => CloseRequested?.Invoke(false);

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
