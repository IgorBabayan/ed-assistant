using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.LinuxTextToSpeech;

public sealed class LinuxTextToSpeechPlugin : IPlugin
{
    public string Id => "linux-text-to-speech";
    public string Name => "Linux Text-to-Speech";
    public Version Version => typeof(LinuxTextToSpeechPlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        // Installed on another OS: stay out of the voice settings
        if (!OperatingSystem.IsLinux())
            return;

        // Both are offered; Settings → Voice lists the ones installed (speech-dispatcher first)
        services.AddSingleton<ITextToSpeechEngine, SpeechDispatcherEngine>();
        services.AddSingleton<ITextToSpeechEngine, EspeakEngine>();
    }

    public IEnumerable<PluginPage> GetPages() => [];
}
