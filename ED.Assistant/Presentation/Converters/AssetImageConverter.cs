using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ED.Assistant.Presentation.Converters;

/// <summary>
/// Turns an avares:// path into a bitmap. Each picture is decoded once and shared by
/// every control that shows it (sidebar, event list rows, ...).
/// </summary>
public sealed class AssetImageConverter : IValueConverter
{
    public static AssetImageConverter Instance { get; } = new();

    private static readonly ConcurrentDictionary<string, Lazy<Bitmap?>> Cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string { Length: > 0 } path ? Cache.GetOrAdd(path, Load).Value : null;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static Lazy<Bitmap?> Load(string path) => new(() =>
    {
        var uri = new Uri(path);
        if (!AssetLoader.Exists(uri))
        {
            Debug.WriteLine($"[ASSET IMAGE] NOT FOUND: {uri}");
            return null;
        }

        using var stream = AssetLoader.Open(uri);
        return new Bitmap(stream);
    });
}
