using System.Globalization;

namespace ED.Assistant.Plugins.LinuxTextToSpeech;

/// <summary>
/// eSpeak NG (or the older eSpeak) run directly: for systems without speech-dispatcher.
/// The text goes through stdin, so nothing in it can be read as an option.
/// </summary>
internal sealed class EspeakEngine : ITextToSpeechEngine
{
    internal static readonly string[] Executables = ["espeak-ng", "espeak"];

    // eSpeak's default speed
    internal const int NormalWordsPerMinute = 175;

    private readonly Lazy<string?> _path = new(() => Executables.Select(SpeechProcess.FindOnPath).FirstOrDefault(p => p is not null));
    private Task<IReadOnlyList<SpeechVoice>>? _voices;

    public string Id => "linux-espeak";
    public string Name => "eSpeak NG";

    public bool IsAvailable => OperatingSystem.IsLinux() && _path.Value is not null;

    public Task<IReadOnlyList<SpeechVoice>> GetVoicesAsync(CancellationToken cancellationToken = default)
    {
        var voices = _voices;
        if (voices is null || voices.IsFaulted || voices.IsCanceled)
            _voices = voices = LoadVoicesAsync();

        return voices.WaitAsync(cancellationToken);
    }

    public Task SpeakAsync(string text, SpeechOptions options, CancellationToken cancellationToken = default)
    {
        var path = _path.Value ?? throw new InvalidOperationException("eSpeak is not installed.");
        // eSpeak plays the audio itself: killing it stops the speech
        return SpeechProcess.RunAsync(path, BuildArguments(options), text, cancellationToken);
    }

    internal static IReadOnlyList<string> BuildArguments(SpeechOptions options)
    {
        options = options.Normalize();
        var args = new List<string>(7)
        {
            "-s", SpeechProcess.WordsPerMinute(NormalWordsPerMinute, options.Rate).ToString(CultureInfo.InvariantCulture),
            "-a", options.Volume.ToString(CultureInfo.InvariantCulture) // amplitude 0…200, 100 is normal
        };

        if (!string.IsNullOrWhiteSpace(options.VoiceId))
        {
            args.Add("-v");
            args.Add(options.VoiceId);
        }

        args.Add("--stdin");
        return args;
    }

    /// <summary>
    /// Parses <c>espeak-ng --voices</c>:
    /// "Pty Language Age/Gender VoiceName File Other Languages", voice names use '_' for spaces.
    /// </summary>
    internal static IReadOnlyList<SpeechVoice> ParseVoices(string output)
    {
        var voices = new List<SpeechVoice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in output.Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                continue; // header or blank line

            var language = parts[1];
            if (!seen.Add(language))
                continue;

            voices.Add(new SpeechVoice(language, parts[3].Replace('_', ' '), language));
        }

        return voices;
    }

    private async Task<IReadOnlyList<SpeechVoice>> LoadVoicesAsync()
    {
        var path = _path.Value ?? throw new InvalidOperationException("eSpeak is not installed.");
        return ParseVoices(await SpeechProcess.ReadOutputAsync(path, ["--voices"], CancellationToken.None));
    }
}
