using Avalonia.Data.Converters;
using Material.Icons;

namespace ED.Assistant.Plugins.Spansh.ViewModels;

/// <summary>Converters of the Expedition page.</summary>
public static class ExpeditionTexts
{
    /// <summary>"NEXT STOP" while the route runs, "ROUTE COMPLETE" after the last stop.</summary>
    public static readonly IValueConverter NextHeading = new FuncValueConverter<bool, string>(complete =>
        complete ? "ROUTE COMPLETE" : "NEXT STOP");

    /// <summary>A ticked stop shows a filled check, an open one an empty circle.</summary>
    public static readonly IValueConverter TickIcon = new FuncValueConverter<bool, MaterialIconKind>(visited =>
        visited ? MaterialIconKind.CheckCircle : MaterialIconKind.CircleOutline);
}
