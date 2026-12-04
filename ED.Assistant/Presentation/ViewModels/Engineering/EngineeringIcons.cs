using Avalonia.Data.Converters;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Engineering;

/// <summary>Icons of the Engineering page.</summary>
public static class EngineeringIcons
{
	/// <summary>A material held in full gets a tick, a missing one a warning.</summary>
	public static readonly IValueConverter Status = new FuncValueConverter<bool, MaterialIconKind>(covered =>
		covered ? MaterialIconKind.CheckCircleOutline : MaterialIconKind.AlertCircleOutline);
}
