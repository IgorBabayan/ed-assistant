using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.NeuralTextToSpeech.Voices;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Settings;

/// <summary>A model folder (or a downloaded archive) as Settings shows it.</summary>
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
    private readonly Action<string> _open;
    private readonly Func<DateTime> _now;

    internal NeuralVoicesSettingsViewModel(VoiceCatalog catalog)
        : this(catalog, ShellLauncher.Open, () => DateTime.Now)
    {
    }

    internal NeuralVoicesSettingsViewModel(VoiceCatalog catalog, Action<string> open, Func<DateTime> now)
    {
        _catalog = catalog;
        _open = open;
        _now = now;
    }

    public string VoicesFolder => _catalog.Root;

    public string Instructions =>
        "Download a Piper (vits-piper-*) or Kokoro (kokoro-*) model and extract it into the voices folder, one " +
        "folder per model. Put the lexicon it needs (e.g. lexicon-en-us.txt, from the same page) in the model's " +
        "folder, or next to the models to share it, and press Refresh. Then choose the neural engine and its voice in Settings → Voice.";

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

        foreach (var archive in snapshot.Archives)
            Models.Add(new VoiceModelRow(archive, "Downloaded archive: extract it into its own folder here, then press Refresh.", false));

        ModelCount = Models.Count;

        // Always a fresh line with the time: pressing Refresh visibly does something even when nothing changed
        var checkedAt = _now().ToString("T", CultureInfo.CurrentCulture);
        var voices = snapshot.Voices().Count;
        StatusText = voices > 0
            ? $"{voices} voice{(voices == 1 ? "" : "s")} ready (checked {checkedAt}). Choose \"Neural voices (sherpa-onnx)\" and a voice in Settings → Voice."
            : $"No usable voice model in the voices folder yet (checked {checkedAt}).";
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
    private void OpenFolder()
    {
        try
        {
            Directory.CreateDirectory(_catalog.Root);
            _open(_catalog.Root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trace.WriteLine($"Neural TTS: can't open {_catalog.Root}: {ex}");
            StatusText = $"Can't open the voices folder: {ex.Message}";
        }
    }

    [RelayCommand]
    private void OpenModelsPage()
    {
        try
        {
            _open(ModelsUrl);
        }
        catch (InvalidOperationException ex)
        {
            Trace.WriteLine($"Neural TTS: can't open {ModelsUrl}: {ex}");
            StatusText = $"Can't open the browser. The models are at {ModelsUrl}";
        }
    }

    [RelayCommand]
    private Task Refresh() => LoadAsync(CancellationToken.None);
}
