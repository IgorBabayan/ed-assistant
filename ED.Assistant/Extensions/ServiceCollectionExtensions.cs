using System.Diagnostics;
using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Colonisation;
using ED.Assistant.Application.Dialog;
using ED.Assistant.Application.Engineering;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Favorites;
using ED.Assistant.Application.Galnet;
using ED.Assistant.Application.History;
using ED.Assistant.Application.Hotkeys;
using ED.Assistant.Application.Linux;
using ED.Assistant.Application.Missions;
using ED.Assistant.Application.Safety;
using ED.Assistant.Application.Navigation;
using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Route;
using ED.Assistant.Application.Settings;
using ED.Assistant.Application.Speech;
using ED.Assistant.Application.Status;
using ED.Assistant.Application.Storage;
using ED.Assistant.Application.Updates;
using ED.Assistant.Data.Repository;
using ED.Assistant.Data.Storage;
using ED.Assistant.Domain.System;
using ED.Assistant.Presentation.ViewModels.ConfirmDialog;
using ED.Assistant.Presentation.ViewModels.Carriers;
using ED.Assistant.Presentation.ViewModels.Colonisation;
using ED.Assistant.Presentation.ViewModels.Combat;
using ED.Assistant.Presentation.ViewModels.Dashboard;
using ED.Assistant.Presentation.ViewModels.Engineering;
using ED.Assistant.Presentation.ViewModels.Evaluator;
using ED.Assistant.Presentation.ViewModels.Exobiology;
using ED.Assistant.Presentation.ViewModels.History;
using ED.Assistant.Presentation.ViewModels.Journal;
using ED.Assistant.Presentation.ViewModels.Material;
using ED.Assistant.Presentation.ViewModels.Mining;
using ED.Assistant.Presentation.ViewModels.Missions;
using ED.Assistant.Presentation.ViewModels.Overlay;
using ED.Assistant.Presentation.ViewModels.Powerplay;
using ED.Assistant.Presentation.ViewModels.Engineers;
using ED.Assistant.Presentation.ViewModels.Gear;
using ED.Assistant.Presentation.ViewModels.Settings;
using ED.Assistant.Presentation.ViewModels.Shell;
using ED.Assistant.Presentation.ViewModels.ShipLocker;
using ED.Assistant.Presentation.ViewModels.Ships;
using ED.Assistant.Presentation.ViewModels.System;
using ED.Assistant.Presentation.Helpers.Overlay;
using ED.Assistant.Presentation.Views.ConfirmDialog;
using ED.Assistant.Presentation.Views.Import;
using ED.Assistant.Presentation.Views.Plugin;
using ED.Assistant.Presentation.Views.Settings;
using ED.Assistant.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Extensions;

internal static class ServiceCollectionExtensions
{
	extension(IServiceCollection services)
	{
		public IServiceCollection RegisterDataServices()
		{
			services.AddSingleton<WindowsPathResolver>()
				.AddSingleton<LinuxPathResolver>()
				.AddSingleton<MacPathResolver>()
				.AddSingleton<IPlatformPathResolver>(_ => PlatformPathResolverFactory.Create());
			return services;
		}

		public IServiceCollection RegisterViewModels()
		{
			services.AddSingleton<MainWindowViewModel>()
				.AddSingleton<JournalSessionViewModel>()
				.AddSingleton<ConfirmDialogViewModel>()
				.AddSingleton<SettingsViewModel>()
				.AddSingleton<PluginsSettingsViewModel>()
				.AddSingleton<VoiceSettingsViewModel>()
				.AddSingleton<HotkeysSettingsViewModel>()
				.AddSingleton<BackupSettingsViewModel>()
				.AddSingleton<DashboardViewModel>()
				.AddSingleton<SystemViewModel>()
				.AddSingleton<ExobiologyViewModel>()
				.AddSingleton<EngineeringViewModel>()
				.AddSingleton<JournalViewModel>()
				.AddSingleton<MaterialViewModel>()
				.AddSingleton<EvaluatorViewModel>()
				.AddSingleton<ShipLockerViewModel>()
				.AddSingleton<ShipViewModel>()
				.AddSingleton<MissionsViewModel>()
				.AddSingleton<MiningViewModel>()
				.AddSingleton<CarrierViewModel>()
				.AddSingleton<SessionsViewModel>()
				.AddSingleton<ColonisationViewModel>()
				.AddSingleton<CombatViewModel>()
				.AddSingleton<PowerplayViewModel>()
				.AddSingleton<EngineersViewModel>()
				.AddSingleton<GearViewModel>();
			return services;
		}

		public IServiceCollection RegisterServices()
		{
			services.AddSingleton<IPathFinder, PathFinder>()
				.AddSingleton<ISettingsStorage, SettingsStorage>()
				.AddSingleton<IFavoritesStore, FavoritesStore>()
				.AddSingleton<IEngineeringPlanStore, EngineeringPlanStore>()
				.AddSingleton<IOverlayStateStore, OverlayStateStore>()
				.AddSingleton<IExplorationOverlayStateStore, ExplorationOverlayStateStore>()
				.AddSingleton<ISidebarStateStore, SidebarStateStore>()
				.AddSingleton<IExpansionStateStore, ExpansionStateStore>()
				// The app's own overlay blocks, before the plugins' (they're registered later)
				.AddSingleton<IPluginOverlaySection, MissionsOverlaySection>()
				.AddSingleton<IPluginOverlaySection, MiningOverlaySection>()
				.AddSingleton<IPluginOverlaySection, CarrierOverlaySection>()
				.AddSingleton<IPluginOverlaySection, ColonisationOverlaySection>()
				.AddSingleton<IPluginOverlaySection, CombatOverlaySection>()
				.AddSingleton<IPluginOverlaySection, PowerplayOverlaySection>()
				.AddSingleton<OverlayViewModel>()
				.AddSingleton<IOverlayClickThrough, OverlayClickThrough>()
				.AddSingleton<IOverlayService, OverlayService>()
				.AddSingleton<ExplorationOverlayViewModel>()
				.AddSingleton<IExplorationOverlayService, ExplorationOverlayService>()
				.AddSingleton<ILogStorage, LogStorage>()
				.AddSingleton<IDialogService, DialogService>()
				.AddSingleton<IFolderPickerService, FolderPickerService>()
				.AddSingleton<IUrlLauncher, UrlLauncher>()
				.AddSingleton<IGalnetNews, GalnetService>()
				.AddSingleton<ISettingsBackup, SettingsBackup>()
				.AddSingleton<ISessionHistory, SessionHistory>()
				.AddSingleton<IJournalStateStore, JournalStateStore>()
				.AddSingleton<IJournalLoaderService, JournalLoaderService>()
				.AddSingleton<INavigationStore, NavigationStore>()
				.AddSingleton<INavigationService, NavigationService>()
				.AddSingleton<IJournalStateApplier, JournalStateApplier>()
				.AddSingleton<IJournalWatchService, JournalWatchService>()
				.AddSingleton<IDbPathProvider, DbPathProvider>()
				.AddSingleton<IGenusCatalog, GenusCatalog>()
				.AddSingleton<IEvaluatorSyncService, EvaluatorSyncService>()
				.AddSingleton<IEvaluatorImportService, EvaluatorImportService>()
				.AddSingleton<IUnsoldDataService, UnsoldDataService>()
				.AddSingleton<InAppNotificationService>()
				// The platform default, or the notifier of a running plugin (Noctalia)
				.AddSingleton<IDesktopNotifier>(sp =>
					new PluginDesktopNotifier(DesktopNotifierFactory.Create(), sp.GetService<IPluginRuntime>()))
				.AddSingleton<AlertService>()
				.AddSingleton(sp => new VoiceAnnouncer(
					sp.GetRequiredService<ISpeechService>(),
					() => sp.GetRequiredService<SpeechService>().CurrentSettings,
					sp.GetRequiredService<IGenusCatalog>(),
					sp.GetRequiredService<IUnsoldDataService>()))
				.AddSingleton<BioSignalAlerter>()
				// Said and shown once per mission with an hour or less left
				.AddSingleton<IMissionExpiryWatcher>(sp =>
				{
					var voice = sp.GetRequiredService<VoiceAnnouncer>();
					var alerts = sp.GetRequiredService<AlertService>();
					return new MissionExpiryWatcher((mission, left) =>
					{
						alerts.Notify("Mission expiring", MissionExpiryWatcher.Describe(mission, left),
							global::Material.Icons.MaterialIconKind.ProgressClock);
						voice.MissionExpiring(mission, left);
					});
				})
				.AddSingleton<IStatusWatchService, StatusWatchService>()
				.AddSingleton(sp => new SampleDistanceTracker(
					sp.GetRequiredService<IStatusWatchService>(),
					sp.GetRequiredService<IGenusCatalog>(),
					sp.GetRequiredService<VoiceAnnouncer>()))
				.AddSingleton<ISampleDistanceTracker>(sp => sp.GetRequiredService<SampleDistanceTracker>())
				.AddSingleton<INavRouteWatchService, NavRouteWatchService>()
				.AddSingleton<IMarketWatchService, MarketWatchService>()
				.AddSingleton<IHotkeyActions, AppHotkeyActions>()
				.AddSingleton<HotkeyService>()
				.AddSingleton(sp => new RouteTracker(
					sp.GetRequiredService<INavRouteWatchService>(),
					sp.GetRequiredService<IStatusWatchService>(),
					sp.GetRequiredService<VoiceAnnouncer>()))
				.AddSingleton<IRouteTracker>(sp => sp.GetRequiredService<RouteTracker>())
				// Overheating, interdiction and low fuel off a route, from the live Status.json flags
				.AddSingleton(sp =>
				{
					var voice = sp.GetRequiredService<VoiceAnnouncer>();
					var route = sp.GetRequiredService<IRouteTracker>();
					return new ShipSafetyMonitor(sp.GetRequiredService<IStatusWatchService>(), voice.Warn,
						() => route.Current is not null);
				})
				.AddSingleton<IUpdateService, UpdateService>()
				.AddSingleton<ISystemStructureBuilder, SystemStructureBuilder>()
				.AddSingleton<IPluginInstaller, PluginInstaller>()
				.AddSingleton<IPluginShop>(_ => PluginShop.CreateDefault())
				.AddSingleton<IPluginUpdateChecker, PluginUpdateChecker>()
				.AddSingleton(sp => CreateSpeechService(sp))
				.AddSingleton<ISpeechService>(sp => sp.GetRequiredService<SpeechService>());
			
			if (OperatingSystem.IsWindows())
			{
				services.AddSingleton<IDesktopService, NullDesktopService>()
					.AddSingleton<IUpdateInstaller, WindowsUpdateInstaller>();
			}
			else if (OperatingSystem.IsMacOS())
			{
				services.AddSingleton<IDesktopService, NullDesktopService>()
					.AddSingleton<IUpdateInstaller, MacUpdateInstaller>();
			}
			else if (OperatingSystem.IsLinux())
			{
				services.AddSingleton<IDesktopService, DesktopService>()
					.AddSingleton<IUpdateInstaller, LinuxUpdateInstaller>();
			}
			else
			{
				services.AddSingleton<IDesktopService, NullDesktopService>()
					.AddSingleton<IUpdateInstaller, NullUpdateInstaller>();
			}
			return services;
		}

		public IServiceCollection RegisterWindows()
		{
			services.AddTransient<ConfirmDialogWindow>()
				.AddTransient<ImportFolderWindow>()
				.AddTransient<SettingsWindow>()
				.AddTransient<PluginSettingsDialogWindow>();
			return services;
		}

		// Last call of the registration chain; returns the collection for consistency with the others
		// ReSharper disable once UnusedMethodReturnValue.Global
		public IServiceCollection RegisterDbServices()
		{
			services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
			services.AddScoped<IUnitOfWork, UnitOfWork>();
		
			return services;
		}
	}

	// The engines of the running plugins, kept up to date as plugins are loaded and unloaded
	private static SpeechService CreateSpeechService(IServiceProvider provider)
	{
		var storage = provider.GetRequiredService<ISettingsStorage>();
		var pathFinder = provider.GetRequiredService<IPathFinder>();
		return provider.GetService<IPluginRuntime>() is { } runtime
			? new SpeechService(runtime, storage, pathFinder)
			: new SpeechService([], storage, pathFinder);
	}
}
