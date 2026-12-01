using System.Globalization;
using System.Text.RegularExpressions;

namespace ED.Assistant.Plugins.MacTextToSpeech;

/// <summary>macOS speech through <c>/usr/bin/say</c>, which ships with every macOS install.</summary>
internal sealed partial class MacSayTextToSpeechEngine : ITextToSpeechEngine
{
    internal const string SayPath = "/usr/bin/say";

    // say's own default is about 175–200 words per minute
    internal const int NormalWordsPerMinute = 180;

    // Voices don't change while the app runs; listing them starts a process
    private Task<IReadOnlyList<SpeechVoice>>? _voices;

    public string Id => "macos-say";
    public string Name => "macOS (say)";

    public bool IsAvailable { get; } = OperatingSystem.IsMacOS() && File.Exists(SayPath);

    public Task<IReadOnlyList<SpeechVoice>> GetVoicesAsync(CancellationToken cancellationToken = default)
    {
        var voices = _voices;
        // A failed listing is retried instead of being cached
        if (voices is null || voices.IsFaulted || voices.IsCanceled)
            _voices = voices = LoadVoicesAsync();

        return voices.WaitAsync(cancellationToken);
    }

    public Task SpeakAsync(string text, SpeechOptions options, CancellationToken cancellationToken = default)
        => SpeechProcess.RunAsync(SayPath, BuildArguments(text, options), input: null, cancellationToken);

    internal static IReadOnlyList<string> BuildArguments(string text, SpeechOptions options)
    {
        options = options.Normalize();
        var args = new List<string>(5);

        if (!string.IsNullOrWhiteSpace(options.VoiceId))
        {
            args.Add("-v");
            args.Add(options.VoiceId);
        }

        args.Add("-r");
        args.Add(SpeechProcess.WordsPerMinute(NormalWordsPerMinute, options.Rate).ToString(CultureInfo.InvariantCulture));

        // say has no volume option: an embedded speech command sets it. It also means the
        // message never starts with '-', so it can't be read as an option.
        var volume = (options.Volume / 100.0).ToString("0.##", CultureInfo.InvariantCulture);
        args.Add($"[[volm {volume}]] {text}");
        return args;
    }

    /// <summary>
    /// Parses <c>say -v '?'</c>: "Name   culture   # sample", where names may contain spaces
    /// ("Eddy (English (UK))  en_GB    # Hello! My name is Eddy.").
    /// </summary>
    internal static IReadOnlyList<SpeechVoice> ParseVoices(string output)
    {
        var voices = new List<SpeechVoice>();
        foreach (var line in output.Split('\n'))
        {
            var match = VoiceLine().Match(line);
            if (!match.Success)
                continue;

            var name = match.Groups["name"].Value.Trim();
            voices.Add(new SpeechVoice(name, name, match.Groups["culture"].Value.Replace('_', '-')));
        }

        return voices;
    }

    private async Task<IReadOnlyList<SpeechVoice>> LoadVoicesAsync()
        => ParseVoices(await SpeechProcess.ReadOutputAsync(SayPath, ["-v", "?"], CancellationToken.None));

    [GeneratedRegex(@"^(?<name>\S.*?)\s+(?<culture>[a-z]{2,3}(?:[_-][A-Za-z0-9]+)*)\s+#", RegexOptions.CultureInvariant)]
    private static partial Regex VoiceLine();
}
