namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>
/// Which groups of the Exobiology route page are open. Kept in the plugin's settings folder, so a group stays as the
/// commander left it while other pages are visited, across plugin reloads and between runs.
/// </summary>
public sealed record ExobiologyRouteViewState
{
    /// <summary>"Not visited" starts open: the next planets are what the page is for.</summary>
    public bool IsNotVisitedExpanded { get; init; } = true;

    /// <summary>"Visited" starts collapsed.</summary>
    public bool IsVisitedExpanded { get; init; }
}
