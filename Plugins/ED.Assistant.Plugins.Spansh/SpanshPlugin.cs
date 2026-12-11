using ED.Assistant.Plugins.Spansh.Services;
using ED.Assistant.Plugins.Spansh.ViewModels;
using ED.Assistant.Plugins.Spansh.Views;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.Spansh;

/// <summary>
/// Follows a route plotted on spansh.co.uk (Road to Riches, Expressway to Exomastery, neutron
/// plotter): imported from a results link or a CSV export, ticked off as the journal arrives in
/// its systems, shown on the Expedition page and in the overlay.
/// </summary>
public sealed class SpanshPlugin : IPlugin
{
    public string Id => "spansh";
    public string Name => "Spansh";
    public Version Version => typeof(SpanshPlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        services.AddSingleton<IExpeditionStore>(new ExpeditionStore(context));
        services.AddSingleton<ISpanshClient, SpanshClient>();
        services.AddSingleton<IRouteFilePicker, RouteFilePicker>();

        // A background service so it is created at startup and ticks stops whether or not the page is opened
        services.AddSingleton<ExpeditionService>();
        services.AddSingleton<IExpeditionService>(sp => sp.GetRequiredService<ExpeditionService>());
        services.AddSingleton<IPluginBackgroundService>(sp => sp.GetRequiredService<ExpeditionService>());

        services.AddSingleton<IPluginOverlaySection, ExpeditionOverlaySection>();
        // Which groups of the page are open, kept between page visits, plugin reloads and runs
        services.AddSingleton(context.GetSettings<ExpeditionViewState>());
        services.AddSingleton<ExpeditionViewModel>();
    }

    public IEnumerable<PluginPage> GetPages() =>
    [
        new PluginPage("Expedition", MaterialIconKind.MapMarkerPath, typeof(ExpeditionViewModel), () => new ExpeditionView())
    ];
}
