using Avalonia.Data.Converters;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;
using Material.Icons;

namespace ED.Assistant.Plugins.GalaxyPlotter.ViewModels;

/// <summary>Texts and converters of the Galaxy plotter page.</summary>
public static class GalaxyTexts
{
    /// <summary>"NEXT SYSTEM" while the route runs, "ROUTE COMPLETE" after the last one.</summary>
    public static readonly IValueConverter NextHeading = new FuncValueConverter<bool, string>(complete =>
        complete ? "ROUTE COMPLETE" : "NEXT SYSTEM");

    /// <summary>A ticked system shows a filled check, an open one an empty circle.</summary>
    public static readonly IValueConverter TickIcon = new FuncValueConverter<bool, MaterialIconKind>(visited =>
        visited ? MaterialIconKind.CheckCircle : MaterialIconKind.CircleOutline);

    public static string YesNo(bool value) => value ? "Yes" : "No";

    /// <summary>"Refuel here · Neutron star", "Refuel here", "Neutron star" or "Plain jump": what to do at <paramref name="jump"/>.</summary>
    public static string Detail(GalaxyJump jump) => (jump.Refuel, jump.Neutron) switch
    {
        (true, true) => "Refuel here · Neutron star",
        (true, false) => "Refuel here",
        (false, true) => "Neutron star",
        _ => "Plain jump"
    };
}
