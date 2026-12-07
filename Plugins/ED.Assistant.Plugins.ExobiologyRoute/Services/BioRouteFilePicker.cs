using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace ED.Assistant.Plugins.ExobiologyRoute.Services;

/// <summary>Asks for a CSV exported from a Spansh body search.</summary>
public interface IBioRouteFilePicker
{
    /// <param name="owner">A control of the window to open the dialog over.</param>
    /// <returns>The file's path, or null when cancelled.</returns>
    Task<string?> PickCsvAsync(Visual? owner);
}

/// <summary>The platform's open-file dialog, over the window <paramref name="owner"/> is in.</summary>
internal sealed class BioRouteFilePicker : IBioRouteFilePicker
{
    internal static readonly string[] Patterns = ["*.csv"];

    public async Task<string?> PickCsvAsync(Visual? owner)
    {
        if (owner is null || TopLevel.GetTopLevel(owner)?.StorageProvider is not { } storage)
            return null;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import a Spansh body search (CSV)",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Spansh body search (CSV)") { Patterns = Patterns }]
        });

        try
        {
            return files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }
        finally
        {
            foreach (var file in files)
                file.Dispose();
        }
    }
}
