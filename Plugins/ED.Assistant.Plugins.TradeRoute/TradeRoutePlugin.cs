using ED.Assistant.Plugins.TradeRoute.Services;
using ED.Assistant.Plugins.TradeRoute.ViewModels;
using ED.Assistant.Plugins.TradeRoute.Views;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.TradeRoute;

/// <summary>
/// Lists the loops of a Spansh milk run (imported from its results link) grouped as Spansh groups them: one card
/// per loop, opening to its hops with what to buy, where to sell it and the profit per tonne.
/// </summary>
public sealed class TradeRoutePlugin : IPlugin
{
    public string Id => "trade-route";
    public string Name => "Trade route";
    public Version Version => typeof(TradeRoutePlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        services.AddSingleton<ITradeRouteStore>(new TradeRouteStore(context));
        services.AddSingleton<ISpanshResultsClient, SpanshResultsClient>();
        services.AddSingleton<ITradeRouteService, TradeRouteService>();

        // Which loops of the page are open, kept between page visits, plugin reloads and runs
        services.AddSingleton(context.GetSettings<TradeRouteViewState>());
        services.AddSingleton<TradeRouteViewModel>();
    }

    public IEnumerable<PluginPage> GetPages() =>
    [
        new PluginPage("Trade route", MaterialIconKind.SwapHorizontalBold, typeof(TradeRouteViewModel), () => new TradeRouteView())
        {
            Group = PluginPageGroups.Activities
        }
    ];
}
