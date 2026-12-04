using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.NeuralTextToSpeech.Voices;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Settings;

/// <summary>A model folder as Settings shows it.</summary>
/// <param name="Detail">"Piper/VITS · en-US · 1 voice", or why it can't be used.</param>
public sealed record VoiceModelRow(string Name, string Detail, bool IsUsable);

/// <summary>
/// Settings → Neural voices: where voice models go and which ones were found. Voices are picked in
/// Settings → Voice like any other engine's, so there is nothing to save here.
/// </summary>
public sealed partial class NeuralVoicesSettingsViewModel : ObservableObject, IPluginSettingsViewModel
{
    internal const string ModelsUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/tag/tts-models";

    private readonly VoiceCatalog _catalog;

    internal NeuralVoicesSettingsViewModel(VoiceCatalog catalog) => _catalog = catalog;

    public string VoicesFolder => _catalog.Root;

    public string Instructions =>
        "Download a Piper (vits-piper-*) or Kokoro (kokoro-*) model and extract it into the voices folder, one " +
        "folder per model. Put the lexicon it needs (e.g. lexicon-en-us.txt, from the same page) in the model's " +
        "folder, or next to the models to share it. Then choose the neural engine in Settings → Voice.";

    public ObservableCollection<VoiceModelRow> Models { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModels))]
    public partial int ModelCount { get; private set; }

    public bool HasModels => ModelCount > 0;

    [ObservableProperty]
    public partial string? StatusText { get; private set; }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        // Reading the folders touches the disk: not on the UI thread
        var snapshot = await Task.Run(() => _catalog.GetSnapshot(refresh: true), cancellationToken);
        Show(snapshot);
    }

    public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    internal void Show(VoiceSnapshot snapshot)
    {
        Models.Clear();
        foreach (var model in snapshot.Models)
            Models.Add(ToRow(model));

        ModelCount = Models.Count;
        StatusText = snapshot.HasUsableVoices
            ? null
            : "No usable voice model yet: the neural engine appears in Settings → Voice once one is installed.";
    }

    internal static VoiceModelRow ToRow(VoiceModel model)
    {
        if (!model.IsUsable)
            return new VoiceModelRow(model.DisplayName, $"Can't be used: {model.Problem}", false);

        var kind = model.Kind == VoiceModelKind.Kokoro ? "Kokoro" : "Piper/VITS";
        var voices = model.SpeakerCount == 1 ? "1 voice" : $"{model.SpeakerCount} voices";
        var detail = string.IsNullOrEmpty(model.Culture) ? $"{kind} · {voices}" : $"{kind} · {model.Culture} · {voices}";
        return new VoiceModelRow(model.DisplayName, detail, true);
    }

    [RelayCommand]
    private async Task OpenFolder(Window? owner)
    {
        try
        {
            Directory.CreateDirectory(_catalog.Root);
            if (owner is not null)
                await owner.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(_catalog.Root));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Neural TTS: can't open {_catalog.Root}: {ex.Message}");
            StatusText = $"Can't open the voices folder: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task OpenModelsPage(Window? owner)
    {
        if (owner is not null)
            await owner.Launcher.LaunchUriAsync(new Uri(ModelsUrl));
    }

    [RelayCommand]
    private Task Refresh() => LoadAsync(CancellationToken.None);
}
