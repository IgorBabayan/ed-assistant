using System.Globalization;
using Avalonia.Data.Converters;
using Material.Icons;

namespace ED.Assistant.Plugins.ExobiologyRoute.ViewModels;

/// <summary>Converters and counted texts of the Exobiology route page.</summary>
public static class BioTexts
{
    /// <summary>A visited planet shows a filled check, an open one an empty circle.</summary>
    public static readonly IValueConverter TickIcon = new FuncValueConverter<bool, MaterialIconKind>(visited =>
        visited ? MaterialIconKind.CheckCircle : MaterialIconKind.CircleOutline);

    /// <summary>"1,998".</summary>
    internal static string Count(int count) => count.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>"1 planet", "1,998 planets".</summary>
    internal static string Planets(int count) => count == 1 ? "1 planet" : Count(count) + " planets";

    /// <summary>"1 system", "2 systems".</summary>
    internal static string Systems(int count) => count == 1 ? "1 system" : Count(count) + " systems";
}
