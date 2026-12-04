using ED.Assistant.Plugins.Spansh.ViewModels;

namespace ED.Assistant.Plugins.Spansh.Services;

/// <summary>
/// The overlay's EXPEDITION block: the next stop (click to copy), what it's worth, and how far
/// along the route is. Built only when the host asks, which it does only while the overlay is open.
/// </summary>
internal sealed class ExpeditionOverlaySection : IPluginOverlaySection
{
    private readonly IExpeditionService _service;

    public ExpeditionOverlaySection(IExpeditionService service) => _service = service;

    public PluginOverlayContent? Current => From(ExpeditionDisplay.From(_service.Current));

    public event EventHandler? Changed
    {
        add => _service.Changed += value;
        remove => _service.Changed -= value;
    }

    internal static PluginOverlayContent? From(ExpeditionDisplay display) => !display.IsVisible
        ? null
        : display.IsComplete
            ? new PluginOverlayContent("EXPEDITION", display.NextDetail, [display.Progress])
            : new PluginOverlayContent("EXPEDITION", display.NextSystem, [display.NextDetail, display.Progress], CopyHeadline: true);
}
