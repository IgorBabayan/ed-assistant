using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>
/// A system with two or more planets in one group: one header (system, "3 planets", their signals) that opens
/// and closes the list of its planets, drawn as a tree under it. A system with one planet stays a plain <see cref="BioPlanetRow"/>.
/// Kept per group while a route is shown, so marking a planet or switching the filter keeps the system open
/// or closed and only touches the planets that changed.
/// </summary>
public sealed partial class BioSystemRow(string system, bool isVisited) : ObservableObject
{
    public string System { get; } = system;

    /// <summary>In the "Visited" group: the header is dimmed like its planets.</summary>
    public bool IsVisited { get; } = isVisited;

    /// <summary>The system's planets in this group, in the group's order.</summary>
    public RowCollection<BioPlanetRow> Planets { get; } = new();

    /// <summary>Closed by default: the system is one line until it is opened.</summary>
    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>"3 planets", in the planet column of the header.</summary>
    [ObservableProperty]
    public partial string PlanetsText { get; private set; } = string.Empty;

    /// <summary>The planets' biological signals added up; "—" when the source gave none.</summary>
    [ObservableProperty]
    public partial string Signals { get; private set; } = "—";

    /// <summary>Every planet of the system is sampled already (shown when the filter is off).</summary>
    [ObservableProperty]
    public partial bool IsCollected { get; private set; }

    public string ToggleTip => IsExpanded ? "Hide the system's planets" : "Show the system's planets";

    /// <summary>On the header's mark: it moves every planet listed under the system to the other group.</summary>
    public string MarkTip => IsVisited ? "Mark all planets as not visited" : "Mark all planets as visited";

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ToggleTip));

    [RelayCommand]
    private void Toggle() => IsExpanded = !IsExpanded;

    /// <summary>Shows <paramref name="planets"/>: one reset for a new route or filter, otherwise only what differs.</summary>
    internal void SetPlanets(IReadOnlyList<BioPlanetRow> planets, bool reset)
    {
        if (reset)
            Planets.ResetTo(planets);
        else
            Planets.SyncTo(planets);

        var signals = 0;
        var collected = true;
        for (var i = 0; i < planets.Count; i++)
        {
            planets[i].IsLastInSystem = i == planets.Count - 1;
            signals += Math.Max(0, planets[i].Planet.BiologicalSignals);
            collected &= planets[i].IsCollected;
        }

        PlanetsText = BioTexts.Planets(planets.Count);
        Signals = signals > 0 ? signals.ToString(CultureInfo.InvariantCulture) : "—";
        IsCollected = collected;
    }
}
