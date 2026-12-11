using ED.Assistant.Plugins.ExobiologyRoute.Services;
using ED.Assistant.Plugins.ExobiologyRoute.ViewModels;
using ED.Assistant.Plugins.ExobiologyRoute.Views;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.ExobiologyRoute;

/// <summary>
/// Lists the planets of a Spansh body search (imported from its link or a CSV export) with their
/// biological signals, leaving out by default those someone has already sampled. Planets are split
/// into "Not visited" and "Visited"; landing on one marks it visited.
/// </summary>
public sealed class ExobiologyRoutePlugin : IPlugin
{
    public string Id => "exobiology-route";
    public string Name => "Exobiology route";
    public Version Version => typeof(ExobiologyRoutePlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        services.AddSingleton<IBioRouteStore>(new BioRouteStore(context));
        services.AddSingleton<ISpanshBodiesClient, SpanshBodiesClient>();
        services.AddSingleton<IBioRouteFilePicker, BioRouteFilePicker>();

        // A background service so it is created at startup and marks landings whether or not the page is opened
        services.AddSingleton<BioRouteService>();
        services.AddSingleton<IBioRouteService>(sp => sp.GetRequiredService<BioRouteService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<BioRouteService>());

        // Which groups of the page are open, kept between page visits, plugin reloads and runs
        services.AddSingleton(context.GetSettings<ExobiologyRouteViewState>());
        services.AddSingleton<ExobiologyRouteViewModel>();
    }

    public IEnumerable<PluginPage> GetPages() =>
    [
        new PluginPage("Exobiology route", MaterialIconKind.Leaf, typeof(ExobiologyRouteViewModel), () => new ExobiologyRouteView())
        {
            Group = PluginPageGroups.Exploration
        }
    ];
}
