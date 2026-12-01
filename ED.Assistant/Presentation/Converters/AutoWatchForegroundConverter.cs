using Avalonia.Data.Converters;
using Avalonia.Media.Immutable;
using System.Globalization;

namespace ED.Assistant.Presentation.Converters;

public sealed class AutoWatchForegroundConverter : IValueConverter
{
	// Status dot colours of the design; shared immutable brushes instead of a new one per update
	internal static readonly IImmutableSolidColorBrush Active = new ImmutableSolidColorBrush(Color.Parse("#3DDC97"));
	internal static readonly IImmutableSolidColorBrush Inactive = new ImmutableSolidColorBrush(Color.Parse("#F0453A"));

	public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
		=> value is true ? Active : Inactive;

	public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
		=> throw new NotSupportedException();
}
