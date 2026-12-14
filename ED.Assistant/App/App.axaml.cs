using System.Diagnostics;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ED.Assistant.Application.History;
using ED.Assistant.Application.Hotkeys;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Plugins;
using ED.Assistant.Application.Settings;
using ED.Assistant.Data;
using ED.Assistant.Data.Storage;
using ED.Assistant.Domain.Config;
using ED.Assistant.Extensions;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.ViewModels.Plugin;
using ED.Assistant.Presentation.ViewModels.Shell;
using ED.Assistant.Presentation.Views.Shell;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.App;

public class App : Avalonia.Application
{
    private ServiceProvider? _provider;
    private MainWindowViewModel? _mainViewModel;

    // Read from the instance pipe's thread; null until the main window exists and after shutdown starts
    private static volatile MainWindow? s_mainWindow;

    /// <summary>
    /// Another start of the app asked for the window: show it, restore it if minimized and focus it.
    /// Requests before the window exists are dropped, the window is about to appear anyway.
    /// </summary>
    internal static void ActivateMainWindow()
    {
        if (s_mainWindow is { } window)
            Dispatcher.UIThread.Post(window.BringToFront);
    }

    internal void DisposeServices()
    {
        s_mainWindow = null;
        if (_provider is null)
            return;

        // Stop plugin background work first: it may still be reading journals or writing to the DB
        _provider.GetService<PluginRuntime>()?.Stop();

        _mainViewModel?.Dispose();
        // Stop background database work before disposing its dependencies.
        if (_mainViewModel is not null)
            _provider.GetRequiredService<IJournalWatchService>().Dispose();
        _provider.Dispose();
        Presentation.Converters.BiologyImageConverter.ClearCache();
        _provider = null;
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // An exception on the UI thread closes the app before the process-wide handler sees its stack
        Dispatcher.UIThread.UnhandledException += (_, e) => Program.Crashes?.Write("UI thread exception", e.Exception);

        // A settings backup restored last time goes into place before anything reads the settings
        ApplyPendingRestore();

        // Create service collection and register services from ED.Assistant.Data
        var services = new ServiceCollection();
        services.RegisterDataServices()
			.RegisterServices()
			.RegisterViewModels()
            .RegisterWindows()
            .AddMemoryCache()
            .AddDbContext<AppDbContext>((sp, options) =>
			{
                var dbPathProvider = sp.GetRequiredService<IDbPathProvider>();
				options.UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = dbPathProvider.GetDatabasePath() }.ToString());
			})
			.RegisterDbServices();

        var startupSettings = LoadStartupSettings();
        RegisterPlugins(services);

		// Build provider and keep a reference to it for later use.
		var provider = _provider = services.BuildServiceProvider();

		if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Synchronous on purpose: MainWindow must be assigned before this method returns,
            // otherwise the classic desktop lifetime starts without a window (async void also
            // turned any migration exception into an unobserved crash).
	        using (var scope = provider.CreateScope())
	        {
		        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                dbContext.Database.Migrate();
	        }
	        
	        try
	        {
		        provider.GetRequiredService<IPluginUninstaller>().CompletePendingRemovals();
	        }
	        catch (Exception ex)
	        {
		        Trace.WriteLine($"Completing pending addon removals failed: {ex}");
	        }

			// Before the main window, so their pages are in the sidebar from the start
			var pluginRuntime = provider.GetRequiredService<PluginRuntime>();
			pluginRuntime.LoadEnabled(startupSettings.IsAddonEnabled);

			// Resolve the MainWindowViewModel from DI and assign as DataContext
			desktop.MainWindow = s_mainWindow = new MainWindow
            {
                DataContext = _mainViewModel = provider.GetRequiredService<MainWindowViewModel>()
            };

			// Records game sessions as they end, whatever page is open
			try
			{
				provider.GetRequiredService<ISessionHistory>();
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Starting the session history failed: {ex}");
			}

			// The overlay and the exobiology & explorer popup come back if they were open when the app last closed
			try
			{
				provider.GetRequiredService<IOverlayService>().RestoreIfWasOpen();
				provider.GetRequiredService<IExplorationOverlayService>().RestoreIfWasOpen();
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Restoring the overlay failed: {ex}");
			}

			// Global hotkeys set in Settings (nothing starts while none is set)
			try
			{
				_ = provider.GetRequiredService<HotkeyService>().StartAsync();
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Starting the hotkeys failed: {ex}");
			}

            // After the host migration, so plugins can add their tables to an up-to-date database
            pluginRuntime.StartBackgroundServices();
		}

        base.OnFrameworkInitializationCompleted();
    }
    
    private static void ApplyPendingRestore()
    {
	    try
	    {
		    var pathFinder = new PathFinder(PlatformPathResolverFactory.Create());
		    var restored = SettingsBackup.ApplyPending(
			    IOPath.GetDirectoryName(pathFinder.GetConfigPath()) ?? string.Empty, SettingsBackup.DefaultPluginDataRoot);
		    if (restored > 0)
			    Trace.WriteLine($"Restored {restored} settings files from a backup");
	    }
	    catch (Exception ex)
	    {
		    // A failed restore must not stop the app: the settings it had stay
		    Trace.WriteLine($"Applying a settings restore failed: {ex}");
	    }
    }

    private static AppSettings LoadStartupSettings()
    {
	    try
	    {
		    var pathFinder = new PathFinder(PlatformPathResolverFactory.Create());
		    return new SettingsStorage().Load(pathFinder.GetConfigPath());
	    }
	    catch (Exception ex)
	    {
		    // A broken or unreadable config must not stop the app: every addon counts as enabled
		    Trace.WriteLine($"Can't read settings at startup: {ex}");
		    return new AppSettings();
	    }
    }

    /// <summary>
    /// Plugins are loaded by <see cref="PluginRuntime"/> into containers of their own, so they can be loaded and
    /// unloaded while the app runs (Settings → Plugins needs no restart).
    /// </summary>
    private static void RegisterPlugins(IServiceCollection services)
    {
        var pluginsRoot = IOPath.Combine(
	        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ed-assistant", "plugins");

        // Before discovery: updates whose folder was locked last time are swapped in now
        PluginInstaller.ApplyPendingInstalls(pluginsRoot);
        // Explorer and Market Connector ship with the app: installed (and so enabled) on first start;
        // every other plugin is only offered for download
        BundledPlugins.Install(BundledPlugins.DefaultSource, pluginsRoot);
        var catalog = PluginCatalog.Create(pluginsRoot);
        
        services.AddSingleton(catalog)
	        .AddSingleton<IPluginCatalog>(catalog)
	        .AddSingleton<IPluginUninstaller, PluginUninstaller>()
	        .AddSingleton<PluginHost>()
	        .AddSingleton<IPluginHost>(sp => sp.GetRequiredService<PluginHost>())
	        .AddSingleton<IPluginJournalPublisher>(sp => sp.GetRequiredService<PluginHost>())
	        .AddSingleton(sp => new PluginRuntime(catalog, sp.GetRequiredService<IPluginHost>(),
		        sp.GetRequiredService<IDbPathProvider>().GetDatabasePath(), () => sp.GetService<ISpeechService>(),
		        sp.GetRequiredService<ISettingsStorage>()))
	        .AddSingleton<IPluginRuntime>(sp => sp.GetRequiredService<PluginRuntime>())
	        .AddSingleton<IPluginRegistry, PluginRegistry>();
    }
}
