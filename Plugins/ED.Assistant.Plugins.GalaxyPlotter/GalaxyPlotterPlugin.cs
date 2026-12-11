using ED.Assistant.Plugins.GalaxyPlotter.Services;
using ED.Assistant.Plugins.GalaxyPlotter.ViewModels;
using ED.Assistant.Plugins.GalaxyPlotter.Views;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.GalaxyPlotter;

/// <summary>
/// Follows a route plotted with Spansh's Galaxy Plotter (spansh.co.uk/exact-plotter), imported
/// from its results link: every system with its refuel and neutron marks, split into "Not visited"
/// and "Visited", ticked off as the journal arrives in them.
/// </summary>
public sealed class GalaxyPlotterPlugin : IPlugin
{
    public string Id => "galaxy-plotter";
    public string Name => "Galaxy plotter";
    public Version Version => typeof(GalaxyPlotterPlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        services.AddSingleton<IGalaxyRouteStore>(new GalaxyRouteStore(context));
        services.AddSingleton<IGalaxyPlotterClient, GalaxyPlotterClient>();

        // A background service so it is created at startup and ticks systems whether or not the page is opened
        services.AddSingleton<GalaxyPlotterService>();
        services.AddSingleton<IGalaxyPlotterService>(sp => sp.GetRequiredService<GalaxyPlotterService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<GalaxyPlotterService>());

        // Which groups of the page are open, kept between page visits, plugin reloads and runs
        services.AddSingleton(context.GetSettings<GalaxyPlotterViewState>());
        services.AddSingleton<GalaxyPlotterViewModel>();
    }

    public IEnumerable<PluginPage> GetPages() =>
    [
        new PluginPage("Galaxy plotter", MaterialIconKind.RocketLaunch, typeof(GalaxyPlotterViewModel), () => new GalaxyPlotterView())
        {
            Group = PluginPageGroups.Exploration
        }
    ];
}
