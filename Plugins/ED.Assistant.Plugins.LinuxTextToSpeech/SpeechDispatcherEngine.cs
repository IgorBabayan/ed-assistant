using System.Globalization;
using System.Text.RegularExpressions;

namespace ED.Assistant.Plugins.LinuxTextToSpeech;

/// <summary>
/// speech-dispatcher through <c>spd-say</c>: the desktop's own speech service, so it speaks with
/// whatever synthesizer the user configured (eSpeak NG, RHVoice, Piper…).
/// </summary>
internal sealed partial class SpeechDispatcherEngine : ITextToSpeechEngine
{
    internal const string Executable = "spd-say";

    private readonly Lazy<string?> _path = new(() => SpeechProcess.FindOnPath(Executable));
    private Task<IReadOnlyList<SpeechVoice>>? _voices;

    public string Id => "linux-speech-dispatcher";
    public string Name => "speech-dispatcher (spd-say)";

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
        var path = _path.Value ?? throw new InvalidOperationException($"{Executable} is not installed.");

        // Killing spd-say doesn't stop the daemon: cancel what it is still saying
        return SpeechProcess.RunAsync(path, BuildArguments(text, options), input: null, cancellationToken,
            onCancelled: () => _ = SpeechProcess.RunAsync(path, ["--cancel"], input: null, CancellationToken.None)
                .ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted));
    }

    internal static IReadOnlyList<string> BuildArguments(string text, SpeechOptions options)
    {
        options = options.Normalize();
        var args = new List<string>(8)
        {
            "--wait", // return when spoken, so the host's queue knows when to go on
            "--rate", (options.Rate * 10).ToString(CultureInfo.InvariantCulture),          // -100…100
            "--volume", (options.Volume * 2 - 100).ToString(CultureInfo.InvariantCulture)  // -100…100
        };

        if (!string.IsNullOrWhiteSpace(options.VoiceId))
        {
            args.Add("--synthesis-voice");
            args.Add(options.VoiceId);
        }

        // A message starting with '-' would be parsed as an option
        args.Add(text.StartsWith('-') ? " " + text : text);
        return args;
    }

    /// <summary>Parses <c>spd-say -L</c>: a "NAME LANGUAGE VARIANT" header, then one voice per line.</summary>
    internal static IReadOnlyList<SpeechVoice> ParseVoices(string output)
    {
        var voices = new List<SpeechVoice>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var line in output.Split('\n'))
        {
            var match = VoiceLine().Match(line);
            if (!match.Success)
                continue;

            var name = match.Groups["name"].Value.Trim();
            if (name.Equals("NAME", StringComparison.Ordinal) || !seen.Add(name))
                continue;

            voices.Add(new SpeechVoice(name, name, match.Groups["language"].Value));
        }

        return voices;
    }

    private async Task<IReadOnlyList<SpeechVoice>> LoadVoicesAsync()
    {
        var path = _path.Value ?? throw new InvalidOperationException($"{Executable} is not installed.");
        return ParseVoices(await SpeechProcess.ReadOutputAsync(path, ["--list-synthesis-voices"], CancellationToken.None));
    }

    [GeneratedRegex(@"^\s*(?<name>\S.*?)\s+(?<language>[A-Za-z]{2,3}(?:-[A-Za-z0-9]+)*)\s+(?<variant>\S+)\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex VoiceLine();
}
