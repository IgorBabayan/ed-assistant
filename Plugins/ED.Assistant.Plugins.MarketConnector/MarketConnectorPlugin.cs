using ED.Assistant.Plugins.MarketConnector.Carrier;
using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Edsm;
using ED.Assistant.Plugins.MarketConnector.Frontier;
using ED.Assistant.Plugins.MarketConnector.Inara;
using ED.Assistant.Plugins.MarketConnector.Pages;
using ED.Assistant.Plugins.MarketConnector.Services;
using ED.Assistant.Plugins.MarketConnector.Settings;
using Material.Icons;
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
        services.AddSingleton(context.GetSettings<InaraSettings>());

        // Frontier account (EDMC's "Frontier" sign-in) and its Companion API
        services.AddSingleton<IFrontierTokenStore>(new FrontierTokenStore(context));
        services.AddSingleton<IFrontierAuthApi, FrontierAuthApi>();
        services.AddSingleton<IFrontierSession, FrontierSession>();
        services.AddSingleton<ICapiClient, CapiClient>();
        services.AddSingleton<IEddnSender, EddnClient>();

        // EDDN's replay queue: one try per message, retried later and kept on disk while anything waits
        services.AddSingleton(sp => new EddnOutbox(
            new EddnClient(MarketHttp.Shared, TimeSpan.Zero, TimeProvider.System, attempts: 1),
            sp.GetRequiredService<IPluginSettings<EddnSettings>>(),
            Path.Combine(context.DataDirectory, EddnOutbox.FileName)));
        services.AddSingleton<IEddnOutbox>(sp => sp.GetRequiredService<EddnOutbox>());
        services.AddSingleton<IEddnStatus>(sp => sp.GetRequiredService<EddnOutbox>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<EddnOutbox>());

        // Created at startup: listens for Docked whether or not Settings is ever opened
        services.AddSingleton<StationDataService>();
        services.AddSingleton<IStationDataStatus>(sp => sp.GetRequiredService<StationDataService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<StationDataService>());

        // System, body and scan data from the journal (FSDJump, Scan, FSS, codex...), through the outbox
        services.AddSingleton<SystemDataService>();
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<SystemDataService>());

        // EDSM's journal API: the flight log of the commander set up in Settings → EDSM
        services.AddSingleton<IEdsmApi, EdsmClient>();
        services.AddSingleton<EdsmJournalService>();
        services.AddSingleton<IEdsmStatus>(sp => sp.GetRequiredService<EdsmJournalService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<EdsmJournalService>());

        // Inara's API: location, ship, credits, ranks and statistics of the commander playing
        services.AddSingleton<IInaraApi, InaraClient>();
        services.AddSingleton<InaraService>();
        services.AddSingleton<IInaraStatus>(sp => sp.GetRequiredService<InaraService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<InaraService>());

        // The fleet carrier from CAPI (/fleetcarrier): its own page; the last answer is kept in the data folder
        services.AddSingleton(sp => new CarrierDataService(sp.GetRequiredService<IPluginHost>(),
            sp.GetRequiredService<IFrontierSession>(), sp.GetRequiredService<ICapiClient>(), context));
        services.AddSingleton<ICarrierData>(sp => sp.GetRequiredService<CarrierDataService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<CarrierDataService>());
        services.AddSingleton<CarrierPageViewModel>();

        // Transient: the host resolves a fresh one each time Settings opens
        services.AddTransient<FrontierSettingsViewModel>();
        services.AddTransient<EddnSettingsViewModel>();
        services.AddTransient<EdsmSettingsViewModel>();
        services.AddTransient<InaraSettingsViewModel>();
    }

    public IEnumerable<PluginPage> GetPages() =>
    [
        new PluginPage("Carrier Cargo", MaterialIconKind.Ferry, typeof(CarrierPageViewModel), () => new CarrierPageView())
    ];

    public IEnumerable<PluginSettingsPage> GetSettingsPages() =>
    [
        new PluginSettingsPage("Frontier", typeof(FrontierSettingsViewModel), () => new FrontierSettingsView()),
        new PluginSettingsPage("EDDN", typeof(EddnSettingsViewModel), () => new EddnSettingsView()),
        new PluginSettingsPage("EDSM", typeof(EdsmSettingsViewModel), () => new EdsmSettingsView()),
        new PluginSettingsPage("Inara", typeof(InaraSettingsViewModel), () => new InaraSettingsView())
    ];
}
