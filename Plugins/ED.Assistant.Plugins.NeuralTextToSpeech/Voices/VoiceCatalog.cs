using System.Diagnostics;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Voices;

/// <summary>The voice models found under the voices root at one moment.</summary>
internal sealed class VoiceSnapshot(IReadOnlyList<VoiceModel> models, IReadOnlyList<string>? archives = null)
{
    public static VoiceSnapshot Empty { get; } = new([]);

    /// <summary>Every model folder, unusable ones included (Settings shows why).</summary>
    public IReadOnlyList<VoiceModel> Models { get; } = models;

    /// <summary>Downloaded model archives still waiting to be extracted (file names).</summary>
    public IReadOnlyList<string> Archives { get; } = archives ?? [];

    public bool HasUsableVoices { get; } = models.Any(m => m.IsUsable);

    public IReadOnlyList<SpeechVoice> Voices() => [.. Models.SelectMany(m => m.Voices())];

    /// <summary>
    /// The model and speaker of <paramref name="voiceId"/>; for null (the default voice), an unknown id or a
    /// speaker the model doesn't have, false.
    /// </summary>
    public bool TryFind(string? voiceId, out VoiceModel model, out int speaker)
    {
        model = null!;
        speaker = 0;
        if (!VoiceRef.TryParse(voiceId, out var voice))
            return false;

        if (Find(voice.Key) is { } byKey && voice.Speaker < byKey.SpeakerCount)
        {
            model = byKey;
            speaker = voice.Speaker;
            return true;
        }

        // A single-speaker folder whose own name ends in "#<number>"
        if (Find(voiceId!) is { } byFolder)
        {
            model = byFolder;
            return true;
        }

        return false;
    }

    /// <summary>The voice "System default" speaks with: the first usable model's first speaker.</summary>
    public VoiceModel? Default => Models.FirstOrDefault(m => m.IsUsable);

    private VoiceModel? Find(string key)
        => Models.FirstOrDefault(m => m.IsUsable && string.Equals(m.Key, key, StringComparison.Ordinal));
}

/// <summary>
/// Voice model folders under <see cref="Root"/>, each one an extracted sherpa-onnx TTS model
/// (e.g. <c>vits-piper-en_US-amy-low</c>, <c>kokoro-en-v0_19</c>). Only file names are read, never the
/// models themselves, and the result is kept for a few seconds: <see cref="ITextToSpeechEngine.IsAvailable"/>
/// asks before every announcement.
/// </summary>
internal sealed class VoiceCatalog
{
    internal static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(10);

    internal const string TokensFile = "tokens.txt";
    internal const string KokoroVoicesFile = "voices.bin";
    internal const string SpeakersFile = "speakers.txt";

    // A Kokoro speaker style: 510 positions × 256 float32 values
    internal const long KokoroBytesPerSpeaker = 510L * 256 * sizeof(float);

    private readonly Func<long> _clockMs;
    private readonly Lock _lock = new();
    private VoiceSnapshot? _snapshot;
    private long _scannedAt;

    public VoiceCatalog(string root) : this(root, () => Environment.TickCount64)
    {
    }

    internal VoiceCatalog(string root, Func<long> clockMs)
    {
        Root = root;
        _clockMs = clockMs;
    }

    /// <summary>The folder holding one sub-folder per voice model, plus shared lexicons.</summary>
    public string Root { get; }

    /// <summary>The last scan if it is recent, otherwise a new one. <paramref name="refresh"/> forces a scan.</summary>
    public VoiceSnapshot GetSnapshot(bool refresh = false)
    {
        var now = _clockMs();
        lock (_lock)
        {
            if (!refresh && _snapshot is not null && now - _scannedAt < (long)RefreshInterval.TotalMilliseconds)
                return _snapshot;
        }

        var snapshot = new VoiceSnapshot(Scan(Root), FindArchives(Root));
        lock (_lock)
        {
            _snapshot = snapshot;
            _scannedAt = now;
        }

        return snapshot;
    }

    /// <summary>Reads the model folders under <paramref name="root"/>. Never throws: an unreadable root has no voices.</summary>
    internal static IReadOnlyList<VoiceModel> Scan(string root)
    {
        try
        {
            if (!Directory.Exists(root))
                return [];

            var sharedLexicons = Lexicons(root);
            return
            [
                .. Directory.EnumerateDirectories(root)
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(dir => Read(dir, sharedLexicons))
                    .OfType<VoiceModel>()
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Can't read the voices folder {root}: {ex.Message}");
            return [];
        }
    }

    /// <summary>
    /// The model in <paramref name="directory"/>. A folder holding no model files is reported as unusable, unless
    /// its only sub-folder is the model (an archive extracted into a folder of its own name): that one is used.
    /// </summary>
    /// <param name="key">The voice id: the folder directly under the voices root.</param>
    internal static VoiceModel? Read(string directory, IReadOnlyList<string> sharedLexicons, string? key = null)
    {
        try
        {
            key ??= Path.GetFileName(directory);
            var modelPath = PickModel(Directory.GetFiles(directory, "*.onnx"));
            var tokensPath = Path.Combine(directory, TokensFile);
            if (modelPath is null && !File.Exists(tokensPath))
            {
                var inner = Directory.GetDirectories(directory);
                if (key == Path.GetFileName(directory) && inner.Length == 1 && HasModelFiles(inner[0]))
                    return Read(inner[0], sharedLexicons, key);

                return NotAModel(key, directory);
            }

            var voicesPath = Path.Combine(directory, KokoroVoicesFile);
            var kind = File.Exists(voicesPath) ? VoiceModelKind.Kokoro : VoiceModelKind.Vits;

            var lexicons = Lexicons(directory);
            if (lexicons.Count == 0)
                lexicons = sharedLexicons;

            var names = ReadSpeakerNames(Path.Combine(directory, SpeakersFile));
            var speakers = names.Count > 0
                ? names.Count
                : kind == VoiceModelKind.Kokoro ? KokoroSpeakerCount(new FileInfo(voicesPath).Length) : 1;

            string? problem = null;
            if (modelPath is null)
                problem = "no .onnx model file";
            else if (!File.Exists(tokensPath))
                problem = $"no {TokensFile}";
            else if (lexicons.Count == 0)
                problem = "no lexicon: add the model's lexicon-*.txt to this folder or to the voices folder";

            return new VoiceModel(
                key, directory, kind,
                modelPath ?? string.Empty, tokensPath,
                kind == VoiceModelKind.Kokoro ? voicesPath : null,
                lexicons,
                Sorted(directory, "*.fst"),
                Sorted(directory, "*.far"),
                speakers, names,
                VoiceNames.Culture(key),
                problem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Can't read the voice model {directory}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Files listed in the voices folder itself that are archives to extract, not models.</summary>
    internal static IReadOnlyList<string> FindArchives(string root)
    {
        try
        {
            return Directory.Exists(root)
                ? [.. Directory.EnumerateFiles(root).Select(Path.GetFileName).OfType<string>().Where(IsArchive).Order(StringComparer.OrdinalIgnoreCase)]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static bool IsArchive(string fileName)
        => fileName.EndsWith(".tar.bz2", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith(".tar", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith(".bz2", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
           || fileName.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);

    private static bool HasModelFiles(string directory)
        => File.Exists(Path.Combine(directory, TokensFile)) || Directory.EnumerateFiles(directory, "*.onnx").Any();

    private static VoiceModel NotAModel(string key, string directory)
        => new(key, directory, VoiceModelKind.Vits, string.Empty, string.Empty, null, [], [], [], 1, [],
            VoiceNames.Culture(key), "no voice model here (no .onnx model or tokens.txt): extract a model archive into its own folder");

    /// <summary>
    /// The quantized model when there is one (faster, a quarter of the memory, barely audible difference),
    /// otherwise <c>model.onnx</c> or the only model. Vocoders and the like are never the acoustic model.
    /// </summary>
    internal static string? PickModel(IReadOnlyCollection<string> onnxFiles)
    {
        if (onnxFiles.Count == 0)
            return null;

        var ordered = onnxFiles.Order(StringComparer.OrdinalIgnoreCase).ToList();
        return ordered.FirstOrDefault(f => f.EndsWith(".int8.onnx", StringComparison.OrdinalIgnoreCase))
               ?? ordered.FirstOrDefault(f => string.Equals(Path.GetFileName(f), "model.onnx", StringComparison.OrdinalIgnoreCase))
               ?? ordered[0];
    }

    /// <summary><c>voices.bin</c> holds one fixed-size style per speaker; an odd size means an unknown layout: one speaker.</summary>
    internal static int KokoroSpeakerCount(long voicesBytes)
        => voicesBytes >= KokoroBytesPerSpeaker && voicesBytes % KokoroBytesPerSpeaker == 0
            ? (int)Math.Min(voicesBytes / KokoroBytesPerSpeaker, 1024)
            : 1;

    internal static IReadOnlyList<string> ReadSpeakerNames(string path)
    {
        if (!File.Exists(path))
            return [];

        return
        [
            .. File.ReadLines(path)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith('#'))
        ];
    }

    private static IReadOnlyList<string> Lexicons(string directory) => Sorted(directory, "lexicon*.txt");

    private static IReadOnlyList<string> Sorted(string directory, string pattern)
        => [.. Directory.EnumerateFiles(directory, pattern).Order(StringComparer.OrdinalIgnoreCase)];
}
