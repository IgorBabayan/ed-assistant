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

    /// <summary>"B 2": the body's name without its system's, as listed under the system's header; the full name otherwise.</summary>
    public string ShortBody { get; } = ShortName(planet.System, planet.Body);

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

    /// <summary>The last planet under its system's header: the tree line stops at it.</summary>
    [ObservableProperty]
    public partial bool IsLastInSystem { get; internal set; }

    internal static string ShortName(string system, string body)
    {
        if (body.Length > system.Length + 1
            && body.StartsWith(system, StringComparison.OrdinalIgnoreCase)
            && body[system.Length] == ' ')
        {
            var rest = body.AsSpan(system.Length + 1).Trim();
            if (!rest.IsEmpty)
                return rest.ToString();
        }

        return body;
    }
}
