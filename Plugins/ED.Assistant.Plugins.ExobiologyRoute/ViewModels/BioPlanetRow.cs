using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;

namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>One planet of the list. Texts are built once per import; only the visited mark changes.</summary>
public sealed partial class BioPlanetRow(BioPlanet planet) : ObservableObject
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

    /// <summary>In the "Visited" group. Any planet can be marked, in any order: a body search is no route.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleTip))]
    public partial bool IsVisited { get; set; }

    public string ToggleTip => IsVisited ? "Mark as not visited" : "Mark as visited";
}
