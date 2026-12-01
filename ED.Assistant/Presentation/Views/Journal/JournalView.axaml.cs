using System.Diagnostics;
using System.IO;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ED.Assistant.Presentation.ViewModels.Journal;

namespace ED.Assistant.Presentation.Views.Journal;

public partial class JournalView : UserControl
{
    public JournalView() => InitializeComponent();

    private JournalViewModel? ViewModel => DataContext as JournalViewModel;

    // Clipboard and save dialog belong to the window: they are reached from the view
    private async void OnCopyJsonClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel?.SelectedEntry is { } entry && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
                await clipboard.SetTextAsync(entry.FormattedJson);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Copying the journal line failed: {ex.Message}");
        }
    }

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel is not { } vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true } storage)
                return;

            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export journal lines",
                SuggestedFileName = $"Journal-export-{DateTime.Now:yyyy-MM-dd-HHmm}.log",
                DefaultExtension = "log",
                FileTypeChoices =
                [
                    new FilePickerFileType("Journal lines") { Patterns = ["*.log", "*.jsonl"] }
                ]
            });

            if (file is null)
                return;

            var text = vm.ExportText();
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(text);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Exporting the journal failed: {ex.Message}");
        }
    }
}
