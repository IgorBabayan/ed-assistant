using Avalonia.Data.Converters;
using Material.Icons;

namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>Converters of the Exobiology route page.</summary>
public static class BioTexts
{
    /// <summary>A visited planet shows a filled check, an open one an empty circle.</summary>
    public static readonly IValueConverter TickIcon = new FuncValueConverter<bool, MaterialIconKind>(visited =>
        visited ? MaterialIconKind.CheckCircle : MaterialIconKind.CircleOutline);
}
