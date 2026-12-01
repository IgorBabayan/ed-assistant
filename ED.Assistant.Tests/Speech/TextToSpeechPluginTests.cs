using ED.Assistant.Plugins;
using ED.Assistant.Plugins.LinuxTextToSpeech;
using ED.Assistant.Plugins.MacTextToSpeech;
using ED.Assistant.Plugins.WindowsTextToSpeech;
using Microsoft.Extensions.DependencyInjection;
using LinuxProcess = ED.Assistant.Plugins.LinuxTextToSpeech.SpeechProcess;
using MacProcess = ED.Assistant.Plugins.MacTextToSpeech.SpeechProcess;

namespace ED.Assistant.Tests.Speech;

public sealed class TextToSpeechPluginTests
{
    // ───────────── Registration: each plugin only speaks on its own OS ─────────────

    [Fact]
    public void WindowsPlugin_RegistersItsEngineOnlyOnWindows()
        => Assert.Equal(OperatingSystem.IsWindows(), RegistersEngine(new WindowsTextToSpeechPlugin()));

    [Fact]
    public void MacPlugin_RegistersItsEngineOnlyOnMacOS()
        => Assert.Equal(OperatingSystem.IsMacOS(), RegistersEngine(new MacTextToSpeechPlugin()));

    [Fact]
    public void LinuxPlugin_RegistersBothEnginesOnlyOnLinux()
    {
        var services = Configure(new LinuxTextToSpeechPlugin());
        var engines = services.Where(d => d.ServiceType == typeof(ITextToSpeechEngine)).ToList();

        Assert.Equal(OperatingSystem.IsLinux() ? 2 : 0, engines.Count);
    }

    [Fact]
    public void Plugins_HaveDistinctIdsAndNoPages()
    {
        IPlugin[] plugins = [new WindowsTextToSpeechPlugin(), new MacTextToSpeechPlugin(), new LinuxTextToSpeechPlugin()];

        Assert.Equal(plugins.Length, plugins.Select(p => p.Id).Distinct().Count());
        Assert.All(plugins, p => Assert.Empty(p.GetPages()));
    }

    [Fact]
    public void Engines_AreUnavailableOnOtherSystems()
    {
        Assert.Equal(OperatingSystem.IsMacOS() && File.Exists(MacSayTextToSpeechEngine.SayPath), new MacSayTextToSpeechEngine().IsAvailable);
        if (!OperatingSystem.IsLinux())
        {
            Assert.False(new SpeechDispatcherEngine().IsAvailable);
            Assert.False(new EspeakEngine().IsAvailable);
        }
    }

    // ───────────── Shared speed curve ─────────────

    [Theory]
    [InlineData(0, 180)]
    [InlineData(10, 360)]
    [InlineData(-10, 90)]
    [InlineData(50, 360)]   // clamped
    [InlineData(5, 255)]
    public void WordsPerMinute_DoublesAtFastestAndHalvesAtSlowest(int rate, int expected)
    {
        Assert.Equal(expected, MacProcess.WordsPerMinute(180, rate));
        Assert.Equal(expected, LinuxProcess.WordsPerMinute(180, rate));
    }

    // ───────────── macOS: say ─────────────

    [Fact]
    public void Say_Arguments_CarryVoiceRateAndVolume()
    {
        var args = MacSayTextToSpeechEngine.BuildArguments("Hello Commander", new SpeechOptions("Daniel", 10, 50));

        Assert.Equal(new[] { "-v", "Daniel", "-r", "360", "[[volm 0.5]] Hello Commander" }, args);
    }

    [Fact]
    public void Say_Arguments_DefaultVoice_AndTextStartingWithADash()
    {
        var args = MacSayTextToSpeechEngine.BuildArguments("-5 degrees", SpeechOptions.Default);

        Assert.Equal(new[] { "-r", "180", "[[volm 1]] -5 degrees" }, args);
    }

    [Fact]
    public void Say_ParseVoices()
    {
        const string output = """
            Albert              en_US    # Hello! My name is Albert.
            Eddy (English (UK)) en_GB    # Hello! My name is Eddy.
            Fiona               en-scotland # Hello! My name is Fiona.
            Bad News            en_US    # Hello! My name is Bad News.

            not a voice line
            """;

        var voices = MacSayTextToSpeechEngine.ParseVoices(output);

        Assert.Equal(new[] { "Albert", "Eddy (English (UK))", "Fiona", "Bad News" }, voices.Select(v => v.Id));
        Assert.Equal(new[] { "en-US", "en-GB", "en-scotland", "en-US" }, voices.Select(v => v.Culture));
        Assert.All(voices, v => Assert.Equal(v.Id, v.Name));
    }

    // ───────────── Linux: speech-dispatcher ─────────────

    [Fact]
    public void SpdSay_Arguments_MapRateAndVolumeToItsScale()
    {
        var args = SpeechDispatcherEngine.BuildArguments("Hello", new SpeechOptions("English (America)", 3, 25));

        Assert.Equal(new[] { "--wait", "--rate", "30", "--volume", "-50", "--synthesis-voice", "English (America)", "Hello" }, args);
    }

    [Fact]
    public void SpdSay_Arguments_TextStartingWithADash_IsNotAnOption()
    {
        var args = SpeechDispatcherEngine.BuildArguments("-5 degrees", SpeechOptions.Default);

        Assert.Equal(new[] { "--wait", "--rate", "0", "--volume", "100", " -5 degrees" }, args);
    }

    [Fact]
    public void SpdSay_ParseVoices()
    {
        const string output = """
                             NAME                 LANGUAGE              VARIANT
                        Afrikaans                       af                 none
             English (Great Britain)                    en                 none
             English (America)                          en-US              none
               en-us+klatt                              en-US              klatt
                        Afrikaans                       af                 none
            """;

        var voices = SpeechDispatcherEngine.ParseVoices(output);

        Assert.Equal(new[] { "Afrikaans", "English (Great Britain)", "English (America)", "en-us+klatt" }, voices.Select(v => v.Id));
        Assert.Equal(new[] { "af", "en", "en-US", "en-US" }, voices.Select(v => v.Culture));
    }

    // ───────────── Linux: eSpeak NG ─────────────

    [Fact]
    public void Espeak_Arguments_ReadTheTextFromStdin()
    {
        var args = EspeakEngine.BuildArguments(new SpeechOptions("en-gb", -10, 80));

        Assert.Equal(new[] { "-s", "88", "-a", "80", "-v", "en-gb", "--stdin" }, args);
    }

    [Fact]
    public void Espeak_ParseVoices()
    {
        const string output = """
            Pty Language       Age/Gender VoiceName          File                 Other Languages
             5  af              --/M      Afrikaans          gmw/af
             2  en-gb           --/M      English_(Great_Britain) gmw/en           (en 2)
             5  en-us           --/M      English_(America)  gmw/en-US            (en 3)
             5  en-gb           --/M      Duplicate          gmw/en
            """;

        var voices = EspeakEngine.ParseVoices(output);

        Assert.Equal(new[] { "af", "en-gb", "en-us" }, voices.Select(v => v.Id));
        Assert.Equal(new[] { "Afrikaans", "English (Great Britain)", "English (America)" }, voices.Select(v => v.Name));
    }

    // ───────────── Windows: SAPI ─────────────

    [Theory]
    [InlineData("409", "en-US")]
    [InlineData("409;9", "en-US")]
    [InlineData("407", "de-DE")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("zz", null)]
    [InlineData("0", null)]
    public void Sapi_LanguageAttribute_IsAHexLcid(string? language, string? expected)
        => Assert.Equal(expected, SapiLanguage.ToCulture(language));

    private static bool RegistersEngine(IPlugin plugin)
        => Configure(plugin).Any(d => d.ServiceType == typeof(ITextToSpeechEngine));

    private static ServiceCollection Configure(IPlugin plugin)
    {
        var services = new ServiceCollection();
        plugin.ConfigureServices(services, new NullPluginContext());
        return services;
    }

    private sealed class NullPluginContext : IPluginContext
    {
        public string PluginDirectory => AppContext.BaseDirectory;
        public string DataDirectory => Path.GetTempPath();
        public string DatabasePath => Path.Combine(Path.GetTempPath(), "unused.db");

        public IPluginSettings<T> GetSettings<T>() where T : class, new() => throw new NotSupportedException();
    }
}
