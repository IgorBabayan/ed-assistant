using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins.WindowsTextToSpeech;

public sealed class WindowsTextToSpeechPlugin : IPlugin
{
    public string Id => "windows-text-to-speech";
    public string Name => "Windows Text-to-Speech";
    public Version Version => typeof(WindowsTextToSpeechPlugin).Assembly.GetName().Version ?? new Version(1, 0);

    public void ConfigureServices(IServiceCollection services, IPluginContext context)
    {
        // Installed on another OS (e.g. a shared plugins folder): stay out of the voice settings
        if (!OperatingSystem.IsWindows())
            return;

        // Singleton: one SAPI voice on one STA thread for the app's lifetime; disposed by the host
        services.AddSingleton<ITextToSpeechEngine, SapiTextToSpeechEngine>();
    }

    public IEnumerable<PluginPage> GetPages() => [];
}
