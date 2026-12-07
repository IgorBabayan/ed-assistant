using System.Globalization;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;

namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>One planet of the list. Immutable: its texts are built once per import.</summary>
public sealed class BioPlanetRow(BioPlanet planet)
{
    public BioPlanet Planet { get; } = planet;
    public string System => Planet.System;
    public string Body => Planet.Body;

    /// <summary>"2"; "—" when the source gave no biological signals.</summary>
    public string Signals { get; } = planet.BiologicalSignals > 0
        ? planet.BiologicalSignals.ToString(CultureInfo.InvariantCulture)
        : "—";

    public bool IsCollected => Planet.IsCollected;

    /// <summary>Shown on a sampled planet's row when the filter is off.</summary>
    public string? CollectedTip => IsCollected ? "Already sampled: Spansh lists its genuses" : null;
}
