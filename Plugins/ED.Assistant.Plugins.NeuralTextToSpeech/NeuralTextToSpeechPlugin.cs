using ED.Assistant.Plugins.NeuralTextToSpeech.Settings;
using ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;
using ED.Assistant.Plugins.NeuralTextToSpeech.Voices;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.NeuralTextToSpeech;

public sealed class NeuralTextToSpeechPlugin : IPlugin
{
    /// <summary>Under the plugin's data folder, so uninstalling the plugin removes the models too.</summary>
    internal const string VoicesFolderName = "voices";

    public string Id => "neural-text-to-speech";
    public string Name => "Neural Text-to-Speech";
    public Version Version => typeof(NeuralTextToSpeechPlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        // No native libraries for this OS/CPU: stay out of the voice settings
        if (!SpeechTuning.IsCurrentPlatformSupported())
            return;

        var catalog = new VoiceCatalog(Path.Combine(context.DataDirectory, VoicesFolderName));
        services.AddSingleton(catalog);

        // Singleton: the loaded model, the audio device and the cache live for the app's lifetime; disposed by the host.
        // Constructing it is free: sherpa-onnx and PortAudio load on the first announcement.
        services.AddSingleton<ITextToSpeechEngine>(_ => new SherpaOnnxTextToSpeechEngine(catalog));
        // Transient: the host resolves a fresh one each time Settings opens
        services.AddTransient(_ => new NeuralVoicesSettingsViewModel(catalog));
    }

    public IEnumerable<PluginPage> GetPages() => [];

    // Only where ConfigureServices registered its view model
    public IEnumerable<PluginSettingsPage> GetSettingsPages() => SpeechTuning.IsCurrentPlatformSupported()
        ? [new PluginSettingsPage("Neural voices", typeof(NeuralVoicesSettingsViewModel), () => new NeuralVoicesSettingsView())]
        : [];
}
