using ED.Assistant.Application.Dialog;
using ED.Assistant.Application.Navigation;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Presentation.ViewModels.Dashboard;
using ED.Assistant.Presentation.ViewModels.Engineering;
using ED.Assistant.Presentation.ViewModels.Exobiology;
using ED.Assistant.Presentation.ViewModels.Journal;
using ED.Assistant.Presentation.ViewModels.Material;
using ED.Assistant.Presentation.ViewModels.Settings;
using ED.Assistant.Presentation.ViewModels.ShipLocker;
using ED.Assistant.Presentation.ViewModels.Ships;
using ED.Assistant.Presentation.ViewModels.Missions;
using ED.Assistant.Presentation.ViewModels.Mining;
using ED.Assistant.Presentation.ViewModels.Carriers;
using ED.Assistant.Presentation.ViewModels.Colonisation;
using ED.Assistant.Presentation.ViewModels.Combat;
using ED.Assistant.Presentation.ViewModels.Powerplay;
using ED.Assistant.Presentation.ViewModels.Engineers;
using ED.Assistant.Presentation.ViewModels.Gear;
using ED.Assistant.Presentation.ViewModels.History;
using ED.Assistant.Presentation.ViewModels.System;
using System.ComponentModel;
using System.Diagnostics;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Linux;
using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Updates;
using ED.Assistant.Presentation.Helpers.Dashboard;
using ED.Assistant.Presentation.ViewModels.Evaluator;
using ED.Assistant.Presentation.ViewModels.Import;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.ViewModels.Plugin;

namespace ED.Assistant.Presentation.ViewModels.Shell;

public partial class MainWindowViewModel : LoadableViewModel
{
	private readonly CancellationTokenSource _lifetimeCancellation = new();
	private readonly IDialogService _dialogService;
	private readonly INavigationService _navigationService;
	private readonly ISettingsStorage _settingsStorage;
	private readonly IPathFinder _pathFinder;
	private readonly IJournalWatchService _journalWatchService;
	private readonly IDesktopService _desktopService;
	private readonly IFolderPickerService _folderPickerService;
	private readonly IEvaluatorImportService _evaluatorImportService;
	private readonly IPluginRegistry _pluginRegistry;
	private readonly IUpdateService _updateService;
	private readonly IPluginUpdateChecker? _pluginUpdates;
	private readonly SettingsViewModel _settingsViewModel;

	private static class DefaultState
	{
		public const string Status = "Ready";
		public const string LogFile = "No file loaded";
		public const string LastEvent = "No events yet";
	}

	/// <summary>Commander, ship and system shown in the header.</summary>
	[ObservableProperty]
	public partial DashboardSummary Summary { get; private set; } = DashboardSummary.Empty;

	/// <summary>Import progress or a failure; hidden while it says "Ready".</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasStatus))]
	public partial string Status { get; set; } = DefaultState.Status;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsLogFileLoaded))]
	public partial string LogFile { get; set; } = DefaultState.LogFile;

	[ObservableProperty]
	public partial string LastEvent { get; set; } = DefaultState.LastEvent;

	public bool HasStatus => !string.Equals(Status, DefaultState.Status, StringComparison.Ordinal);

	public bool IsLogFileLoaded => !string.Equals(LogFile, DefaultState.LogFile, StringComparison.Ordinal);

	public string VersionText { get; }

	public INavigationStore NavigationStore { get; }

	public JournalSessionViewModel Session { get; }

	public InAppNotificationService Notifications { get; }

	/// <summary>
	/// The navigation sidebar: groups, favorites, collapsed rail and the quick search (Ctrl+K). Built again when a
	/// plugin's pages come or go; its layout and favorites are kept in sidebar.json, so they stay as they were.
	/// </summary>
	[ObservableProperty]
	public partial SidebarViewModel Sidebar { get; private set; }

	private readonly ISidebarStateStore _sidebarStore;
	private NavigationActivity _activity;

	// Instance properties on purpose: compiled XAML bindings can't target static members
#pragma warning disable CA1822
	public bool IsLinux => OperatingSystem.IsLinux();
#pragma warning restore CA1822

	// The shell header is always on screen and is never a navigation target
	protected override bool IsAlwaysVisible => true;

	public MainWindowViewModel(IDialogService dialogService, SettingsViewModel settingsViewModel,
		INavigationStore navigationStore, IJournalStateStore stateStore, IMemoryCache memoryCache,
		INavigationService navigationService, IJournalLoaderService journalLoader,
		ISettingsStorage settingsStorage, IPathFinder pathFinder,
		IJournalWatchService journalWatchService, IDesktopService desktopService, IFolderPickerService folderPickerService,
		IEvaluatorImportService evaluatorImportService, InAppNotificationService notificationService, IPluginRegistry pluginRegistry,
		IUpdateService updateService, JournalSessionViewModel session, ISidebarStateStore sidebarStore,
		IOverlayService? overlay = null, IPluginUpdateChecker? pluginUpdates = null,
		IExplorationOverlayService? explorationOverlay = null)
			: base(journalLoader, stateStore, memoryCache)
	{
		_overlay = overlay;
		if (_overlay is not null)
			_overlay.IsOpenChanged += OnOverlayChanged;
		_explorationOverlay = explorationOverlay;
		if (_explorationOverlay is not null)
			_explorationOverlay.IsOpenChanged += OnExplorationOverlayChanged;

		NavigationStore = navigationStore;
		Session = session;
		Notifications = notificationService;
		_pluginRegistry = pluginRegistry;
		_updateService = updateService;
		_pluginUpdates = pluginUpdates;

		_journalWatchService = journalWatchService;
		_desktopService = desktopService;
		_folderPickerService = folderPickerService;
		_evaluatorImportService = evaluatorImportService;
		_dialogService = dialogService;
		_settingsStorage = settingsStorage;
		_pathFinder = pathFinder;
		_settingsViewModel = settingsViewModel;
		_navigationService = navigationService;


		if (NavigationStore is INotifyPropertyChanged notify)
		{
			notify.PropertyChanged += OnPropertyChanged;
		}
		
		VersionText = FormatVersion(updateService.CurrentVersion);
		Session.AttachShell(new ShellCommands(SettingsCommand, ImportCommand, AskJournalFolderAsync));
		Session.LoadFailed += OnLoadFailed;

		_sidebarStore = sidebarStore;
		Sidebar = CreateSidebar();
		_pluginRegistry.PagesChanged += OnPluginPagesChanged;
		_ = InitializeAsync(_lifetimeCancellation.Token);
	}

	/// <summary>The always-on-top overlay window is open: the toolbar button shows it.</summary>
	public bool IsOverlayOpen => _overlay?.IsOpen == true;

	public string OverlayToolTip => IsOverlayOpen ? "Close the overlay" : "Open the overlay (always on top)";

	private readonly IOverlayService? _overlay;

	private void OnOverlayChanged(object? sender, EventArgs e)
	{
		OnPropertyChanged(nameof(IsOverlayOpen));
		OnPropertyChanged(nameof(OverlayToolTip));
	}

	[RelayCommand]
	private void ToggleOverlay() => _overlay?.Toggle();

	/// <summary>The exobiology &amp; explorer popup is open: its toolbar button shows it.</summary>
	public bool IsExplorationOverlayOpen => _explorationOverlay?.IsOpen == true;

	public string ExplorationOverlayToolTip => IsExplorationOverlayOpen
		? "Close the exobiology & explorer popup"
		: "Open the exobiology & explorer popup (always on top)";

	private readonly IExplorationOverlayService? _explorationOverlay;

	private void OnExplorationOverlayChanged(object? sender, EventArgs e)
	{
		OnPropertyChanged(nameof(IsExplorationOverlayOpen));
		OnPropertyChanged(nameof(ExplorationOverlayToolTip));
	}

	[RelayCommand]
	private void ToggleExplorationOverlay() => _explorationOverlay?.Toggle();

	protected override void OnDispose()
	{
		if (_overlay is not null)
			_overlay.IsOpenChanged -= OnOverlayChanged;
		if (_explorationOverlay is not null)
			_explorationOverlay.IsOpenChanged -= OnExplorationOverlayChanged;
		_lifetimeCancellation.Cancel();
		_lifetimeCancellation.Dispose();
		if (NavigationStore is INotifyPropertyChanged notify)
		{
			notify.PropertyChanged -= OnPropertyChanged;
		}

		_pluginRegistry.PagesChanged -= OnPluginPagesChanged;
		Session.LoadFailed -= OnLoadFailed;
		Sidebar.Dispose();

		base.OnDispose();
	}

	protected override void UpdateFromState(JournalState state)
	{
		// Read the state here (watcher thread, state is consistent now), apply on the UI thread
		var summary = DashboardSummaryBuilder.Build(state);
		var logFile = string.IsNullOrWhiteSpace(state.FileName) ? DefaultState.LogFile : IOPath.GetFileName(state.FileName);
		var lastEvent = string.IsNullOrWhiteSpace(state.LastEvent?.Event)
			? DefaultState.LastEvent
			: $"Last event: {state.LastEvent!.Event}";
		var activity = NavigationActivity.From(state);

		RunOnUIThread(() =>
		{
			Summary = summary;
			LogFile = logFile;
			LastEvent = lastEvent;
			_activity = activity;
			Sidebar.ApplyActivity(activity);
		});
	}

	private SidebarViewModel CreateSidebar()
	{
		var sidebar = new SidebarViewModel(BuildNavigationItems(),
			new NavigationItemViewModel("Settings", global::Material.Icons.MaterialIconKind.CogOutline, SettingsCommand,
				typeof(SettingsViewModel)),
			_sidebarStore);
		sidebar.UpdateActive(NavigationStore.CurrentViewModel);
		sidebar.ApplyActivity(_activity);
		return sidebar;
	}

	// A plugin was loaded or unloaded (Settings → Plugins): its pages come or go without a restart
	private void OnPluginPagesChanged(object? sender, EventArgs e) => RunOnUIThread(() => _ = ApplyPluginPagesAsync());

	internal async Task ApplyPluginPagesAsync()
	{
		try
		{
			// The page on screen belongs to a plugin that is gone: back to the dashboard before it is disposed
			if (NavigationStore.CurrentViewModel is PluginPageHostViewModel host && !_pluginRegistry.Pages.Contains(host))
				await _navigationService.NavigateToAsync<DashboardViewModel>(_lifetimeCancellation.Token);

			var old = Sidebar;
			Sidebar = CreateSidebar();
			old.Dispose();
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Updating the plugin pages failed: {ex}");
		}
	}
	
	/// <summary>Every page of the sidebar with its group (see <see cref="NavigationGroups"/>).</summary>
	private List<NavigationItemViewModel> BuildNavigationItems()
	{
		const string exploration = NavigationGroups.Exploration;
		const string ship = NavigationGroups.ShipAndEquipment;
		const string activities = NavigationGroups.Activities;
		const string utilities = NavigationGroups.Utilities;

		List<NavigationItemViewModel> items =
		[
			new("Dashboard", NavigationIcons.Dashboard, NavigateToDashboardViewCommand, typeof(DashboardViewModel)),

			new("System", NavigationIcons.System, NavigateToSystemViewCommand, typeof(SystemViewModel), groupKey: exploration),
			new("Exobiology", NavigationIcons.Exobiology, NavigateToExobilogicalViewCommand, typeof(ExobiologyViewModel), groupKey: exploration),

			new("Ship", global::Material.Icons.MaterialIconKind.Rocket, NavigateToShipViewCommand, typeof(ShipViewModel), groupKey: ship),
			new("Engineering", NavigationIcons.Engineering, NavigateToEngineeringViewCommand, typeof(EngineeringViewModel), groupKey: ship),
			new("Engineers & Ranks", global::Material.Icons.MaterialIconKind.HardHat, NavigateToEngineersViewCommand, typeof(EngineersViewModel), groupKey: ship),
			new("Suits & Weapons", global::Material.Icons.MaterialIconKind.Account, NavigateToGearViewCommand, typeof(GearViewModel), groupKey: ship),
			new("Materials", NavigationIcons.Materials, NavigateToMaterialViewCommand, typeof(MaterialViewModel), groupKey: ship),
			new("Ship Locker", NavigationIcons.ShipLocker, NavigateToShipLockerViewCommand, typeof(ShipLockerViewModel), groupKey: ship),
			new("Carrier", global::Material.Icons.MaterialIconKind.Anchor, NavigateToCarrierViewCommand, typeof(CarrierViewModel), groupKey: ship),

			new("Missions", global::Material.Icons.MaterialIconKind.ClipboardListOutline, NavigateToMissionsViewCommand, typeof(MissionsViewModel), groupKey: activities),
			new("Mining", global::Material.Icons.MaterialIconKind.Pickaxe, NavigateToMiningViewCommand, typeof(MiningViewModel), groupKey: activities),
			new("Combat", global::Material.Icons.MaterialIconKind.SwordCross, NavigateToCombatViewCommand, typeof(CombatViewModel), groupKey: activities),
			new("Powerplay", global::Material.Icons.MaterialIconKind.FlagVariant, NavigateToPowerplayViewCommand, typeof(PowerplayViewModel), groupKey: activities),
			new("Colonisation", global::Material.Icons.MaterialIconKind.OfficeBuildingCog, NavigateToColonisationViewCommand, typeof(ColonisationViewModel), groupKey: activities),

			new("Sessions", global::Material.Icons.MaterialIconKind.History, NavigateToSessionsViewCommand, typeof(SessionsViewModel), groupKey: utilities),
			new("Evaluator", NavigationIcons.Evaluator, NavigateToEvaluatorViewCommand, typeof(EvaluatorViewModel), groupKey: utilities),
			new("Journal", NavigationIcons.Journal, NavigateToJournalViewCommand, typeof(JournalViewModel), groupKey: utilities)
		];

		foreach (var host in _pluginRegistry.Pages)
		{
			var cmd = new AsyncRelayCommand(ct => _navigationService.NavigateToAsync(host, ct));
			items.Add(new NavigationItemViewModel(host.Page.Title, host.Page.Icon, cmd,
				typeof(PluginPageHostViewModel), host, key: $"plugin:{host.Page.Title}",
				groupKey: NavigationGroups.ForPluginPage(host.Page.Title, host.Page.Group)));
		}

		return items;
	}

	internal static string FormatVersion(Version version)
		=> $"ED Assistant v{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";

	[RelayCommand]
	private async Task NavigateToDashboardView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not DashboardViewModel)
		{
			await _navigationService.NavigateToAsync<DashboardViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToSystemView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not SystemViewModel)
		{
			await _navigationService.NavigateToAsync<SystemViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToExobilogicalView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not ExobiologyViewModel)
		{
			await _navigationService.NavigateToAsync<ExobiologyViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToJournalView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not JournalViewModel)
		{
			await _navigationService.NavigateToAsync<JournalViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToMaterialView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not MaterialViewModel)
		{
			await _navigationService.NavigateToAsync<MaterialViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToEngineeringView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not EngineeringViewModel)
		{
			await _navigationService.NavigateToAsync<EngineeringViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToShipLockerView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not ShipLockerViewModel)
		{
			await _navigationService.NavigateToAsync<ShipLockerViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToShipView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not ShipViewModel)
		{
			await _navigationService.NavigateToAsync<ShipViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToMissionsView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not MissionsViewModel)
		{
			await _navigationService.NavigateToAsync<MissionsViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToCarrierView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not CarrierViewModel)
		{
			await _navigationService.NavigateToAsync<CarrierViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToCombatView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not CombatViewModel)
		{
			await _navigationService.NavigateToAsync<CombatViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToGearView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not GearViewModel)
		{
			await _navigationService.NavigateToAsync<GearViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToEngineersView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not EngineersViewModel)
		{
			await _navigationService.NavigateToAsync<EngineersViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToPowerplayView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not PowerplayViewModel)
		{
			await _navigationService.NavigateToAsync<PowerplayViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToColonisationView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not ColonisationViewModel)
		{
			await _navigationService.NavigateToAsync<ColonisationViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToSessionsView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not SessionsViewModel)
		{
			await _navigationService.NavigateToAsync<SessionsViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToMiningView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not MiningViewModel)
		{
			await _navigationService.NavigateToAsync<MiningViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task NavigateToEvaluatorView(CancellationToken cancellationToken = default)
	{
		if (NavigationStore.CurrentViewModel is not EvaluatorViewModel)
		{
			await _navigationService.NavigateToAsync<EvaluatorViewModel>(cancellationToken);
		}
	}

	[RelayCommand]
	private async Task Settings(CancellationToken cancellationToken = default)
	{
		var configPath = _pathFinder.GetConfigPath();
		var previous = await _settingsStorage.LoadAsync(configPath, cancellationToken);
        await _settingsViewModel.InitializeAsync(cancellationToken);

		var result = await _dialogService.ShowDialogAsync<SettingsViewModel, bool>(_settingsViewModel);
		if (result)
		{
			var settings = await _settingsStorage.LoadAsync(configPath, cancellationToken);
            await _journalWatchService.StopAsync();
            string? error = null;
            try
            {
                // A folder that can't be read is reported, not thrown: it closed the app
                if (settings.ReadLogsForDays != previous.ReadLogsForDays ||
                    !string.Equals(settings.LogFolder, previous.LogFolder, StringComparison.Ordinal))
                    error = await JournalLoader.TryLoadLastLogsAsync(cancellationToken);
            }
            finally
            {
                await Session.ApplyAsync(settings, cancellationToken);
            }

            if (error is not null)
                OnLoadFailed(error);
		}
	}

	[RelayCommand(CanExecute = nameof(IsLinux))]
	private async Task CreateDesktop(CancellationToken cancellationToken = default)
	{
		_desktopService.BuildDesktopFile();
		await _desktopService.SaveDesktopFileAsync(cancellationToken);
	}
	
	[RelayCommand]
	private async Task Import(CancellationToken cancellationToken = default)
	{
		var folder = await AskImportFolderAsync();
		if (string.IsNullOrWhiteSpace(folder))
			return;

		Status = "Importing bio-samples…";
		try
		{
			// Resolve before importing so the first import result has a subscriber.
            await NavigateToEvaluatorView(cancellationToken);
            var result = await _evaluatorImportService.ImportAsync(folder, cancellationToken);
            Status = result.IsSuccess ? DefaultState.Status : $"Import failed: {result.Error}";
			await NavigateToEvaluatorView(cancellationToken);
		}
		catch (OperationCanceledException)
		{
			Status = DefaultState.Status;
		}
		catch (Exception ex)
		{
			Status = $"Import failed: {ex.Message}";
		}
	}
	
	private async Task<string?> AskJournalFolderAsync()
	{
		if (!DesktopEnvironmentHelper.IsHyprland())
			return await _folderPickerService.PickFolderAsync("Select the Elite Dangerous journal folder",
				startFolder: Session.JournalFolder);

		// No folder picker there (see AskImportFolderAsync): the folder is typed in Settings instead
		await SettingsCommand.ExecuteAsync(null);
		return null;
	}

	private async Task<string?> AskImportFolderAsync()
	{
		if (!DesktopEnvironmentHelper.IsHyprland())
			return await _folderPickerService.PickFolderAsync("Select folder with Elite Dangerous journals");

		using var dialog = new ImportFolderViewModel(_folderPickerService, _pathFinder.GetPathToLogs());
		return await _dialogService.ShowDialogAsync<ImportFolderViewModel, string>(dialog);
	}

	private async Task InitializeAsync(CancellationToken cancellationToken = default)
	{
		try
		{
			await _navigationService.NavigateToAsync<DashboardViewModel>(cancellationToken);
			var settings = await _settingsStorage.LoadAsync(_pathFinder.GetConfigPath(), cancellationToken);
			
			if (settings.AutoUpdate)
				_ = _updateService.CheckAndInstallAsync(cancellationToken);

			// Plugins are never updated in the background: new versions are announced, then updated by hand
			_ = WatchPluginUpdatesAsync(cancellationToken);
			
            string? error;
            try
            {
                error = await JournalLoader.TryLoadLastLogsAsync(cancellationToken);
            }
            finally
            {
                await Session.ApplyAsync(settings, cancellationToken);
            }

            if (error is not null)
                OnLoadFailed(error);
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			// Fire-and-forget from the constructor: never let it throw, but don't hide the reason
			Status = $"Initialization failed: {ex.Message}";
			Debug.WriteLine($"MainWindow initialization failed: {ex}");
		}
	}

	/// <summary>
	/// A little after startup, then every few hours: a toast for each new plugin version. Nothing is installed:
	/// the user updates from Settings → Plugins, which shows the same catalog.
	/// </summary>
	private async Task WatchPluginUpdatesAsync(CancellationToken cancellationToken)
	{
		if (_pluginUpdates is null)
			return;

		try
		{
			await Task.Delay(PluginUpdateChecker.StartupDelay, cancellationToken);
			while (true)
			{
				var updates = await _pluginUpdates.CheckAsync(cancellationToken);
				if (updates.Count > 0)
					Notifications.Show(updates.Count == 1 ? "Plugin update available" : "Plugin updates available",
						PluginUpdateChecker.Describe(updates),
						global::Material.Icons.MaterialIconKind.Update, // global::, else ViewModels.Material wins
						PluginUpdateToastDuration);

				await Task.Delay(PluginUpdateChecker.CheckInterval, cancellationToken);
			}
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Plugin update check failed: {ex}");
		}
	}

	/// <summary>The journals couldn't be read: the status bar says why instead of the app closing.</summary>
	protected override void OnLoadFailed(string error) => Status = FormatLoadError(error);

	internal static string FormatLoadError(string error) => $"Journal load failed: {error}";

	/// <summary>Longer than the usual toast: it asks for something to do.</summary>
	internal static readonly TimeSpan PluginUpdateToastDuration = TimeSpan.FromSeconds(15);

	private void OnPropertyChanged(object? sender, PropertyChangedEventArgs args)
	{
		if (args.PropertyName is not (nameof(NavigationStore.CurrentViewModel) or null or ""))
			return;

		LoadCommand.NotifyCanExecuteChanged();
		Sidebar.UpdateActive(NavigationStore.CurrentViewModel);
	}
}
