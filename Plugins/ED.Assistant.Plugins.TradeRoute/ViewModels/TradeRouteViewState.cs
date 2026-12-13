namespace ED.Assistant.Plugins.TradeRoute.ViewModels;

/// <summary>
/// Which loops of the Trade route page are open. Kept in the plugin's settings folder, so a loop stays as the
/// commander left it while other pages are visited, across plugin reloads and between runs. A new import
/// starts over with only the best loop open.
/// </summary>
public sealed record TradeRouteViewState
{
    /// <summary>The open loops, by their place in Spansh's list (from 0). The best loop starts open.</summary>
    public int[] ExpandedLoops { get; init; } = [0];

    public bool Equals(TradeRouteViewState? other) =>
        other is not null && ExpandedLoops.AsSpan().SequenceEqual(other.ExpandedLoops);

    public override int GetHashCode() => ExpandedLoops.Length;
}
