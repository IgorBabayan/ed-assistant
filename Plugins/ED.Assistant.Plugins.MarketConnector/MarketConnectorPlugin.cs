using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Edsm;
using ED.Assistant.Plugins.MarketConnector.Frontier;
using ED.Assistant.Plugins.MarketConnector.Services;
using ED.Assistant.Plugins.MarketConnector.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.MarketConnector;

public sealed class MarketConnectorPlugin : IPlugin
{
    public string Id => "market-connector";
    public string Name => "Market Connector";
    public Version Version => typeof(MarketConnectorPlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        // Singletons: senders and settings pages share one store per settings type
        services.AddSingleton(context.GetSettings<EddnSettings>());
        services.AddSingleton(context.GetSettings<EdsmSettings>());

        // Frontier account (EDMC's "Frontier" sign-in) and its Companion API
        services.AddSingleton<IFrontierTokenStore>(new FrontierTokenStore(context));
        services.AddSingleton<IFrontierAuthApi, FrontierAuthApi>();
        services.AddSingleton<IFrontierSession, FrontierSession>();
        services.AddSingleton<ICapiClient, CapiClient>();
        services.AddSingleton<IEddnSender, EddnClient>();

        // Created at startup: listens for Docked whether or not Settings is ever opened
        services.AddSingleton<StationDataService>();
        services.AddSingleton<IStationDataStatus>(sp => sp.GetRequiredService<StationDataService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<StationDataService>());

        // EDSM's journal API: the flight log of the commander set up in Settings → EDSM
        services.AddSingleton<IEdsmApi, EdsmClient>();
        services.AddSingleton<EdsmJournalService>();
        services.AddSingleton<IEdsmStatus>(sp => sp.GetRequiredService<EdsmJournalService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<EdsmJournalService>());

        // Transient: the host resolves a fresh one each time Settings opens
        services.AddTransient<FrontierSettingsViewModel>();
        services.AddTransient<EddnSettingsViewModel>();
        services.AddTransient<EdsmSettingsViewModel>();

        // Next: EDDN system/scan data and Inara as IPluginBackgroundService, subscribed to settings.Changed
    }

    public IEnumerable<PluginPage> GetPages() => [];

    public IEnumerable<PluginSettingsPage> GetSettingsPages() =>
    [
        new PluginSettingsPage("Frontier", typeof(FrontierSettingsViewModel), () => new FrontierSettingsView()),
        new PluginSettingsPage("EDDN", typeof(EddnSettingsViewModel), () => new EddnSettingsView()),
        new PluginSettingsPage("EDSM", typeof(EdsmSettingsViewModel), () => new EdsmSettingsView())
    ];
}
