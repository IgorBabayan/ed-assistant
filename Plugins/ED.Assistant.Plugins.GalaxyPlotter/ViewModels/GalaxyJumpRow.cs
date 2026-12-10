using CommunityToolkit.Mvvm.ComponentModel;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;

namespace ED.Assistant.Plugins.GalaxyPlotter.ViewModels;

/// <summary>One system of the route. Texts are fixed per import; only the tick and the group-head marks change.</summary>
public sealed partial class GalaxyJumpRow(GalaxyJump jump) : ObservableObject
{
    public GalaxyJump Jump { get; } = jump;
    public string System => Jump.System;

    /// <summary>Fill the tank here: the row is yellow, as on Spansh.</summary>
    public bool IsRefuel => Jump.Refuel;

    public bool IsNeutron => Jump.Neutron;

    /// <summary>The REFUEL column: "Yes" / "No", as Spansh writes it.</summary>
    public string Refuel => GalaxyTexts.YesNo(Jump.Refuel);

    /// <summary>The NEUTRON column: "Yes" / "No".</summary>
    public string Neutron => GalaxyTexts.YesNo(Jump.Neutron);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleTip))]
    public partial bool IsVisited { get; set; }

    /// <summary>The next system along the route: the first of the "Not visited" group.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle), nameof(ToggleTip))]
    public partial bool IsNext { get; set; }

    /// <summary>The system ticked last: the first of the "Visited" group.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanToggle), nameof(ToggleTip))]
    public partial bool IsLastVisited { get; set; }

    /// <summary>Only the head of each group moves: the next system forward, the last visited one back.</summary>
    public bool CanToggle => IsNext || IsLastVisited;

    public string ToggleTip => (IsVisited, CanToggle) switch
    {
        (true, true) => "Mark as not visited",
        (false, true) => "Mark as visited",
        (true, false) => "Only the last visited system can be marked as not visited",
        _ => "Only the next system can be marked as visited"
    };
}
