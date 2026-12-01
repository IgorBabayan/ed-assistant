using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.MacTextToSpeech;

public sealed class MacTextToSpeechPlugin : IPlugin
{
    public string Id => "mac-text-to-speech";
    public string Name => "macOS Text-to-Speech";
    public Version Version => typeof(MacTextToSpeechPlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        // Installed on another OS: stay out of the voice settings
        if (!OperatingSystem.IsMacOS())
            return;

        services.AddSingleton<ITextToSpeechEngine, MacSayTextToSpeechEngine>();
    }

    public IEnumerable<PluginPage> GetPages() => [];
}
