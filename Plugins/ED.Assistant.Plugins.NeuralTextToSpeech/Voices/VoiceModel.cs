using System.Globalization;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Voices;

internal enum VoiceModelKind
{
    /// <summary>VITS models, Piper voices included: <c>*.onnx</c> + <c>tokens.txt</c>.</summary>
    Vits,

    /// <summary>Kokoro: <c>model.onnx</c> + <c>voices.bin</c> (the speakers' styles) + <c>tokens.txt</c>.</summary>
    Kokoro
}

/// <summary>One voice model folder under the voices root, as found on disk (nothing loaded).</summary>
/// <param name="Key">The folder's name: stable, stored in settings as (the start of) the voice id.</param>
/// <param name="Lexicons">
/// Word → phonemes files. sherpa-onnx 2 dropped eSpeak, so Piper and Kokoro voices need one:
/// the folder's own, else the shared ones in the voices root (e.g. <c>lexicon-en-us.txt</c>).
/// </param>
/// <param name="RuleFsts">Text normalization rules (numbers, dates) some models ship with.</param>
/// <param name="SpeakerNames">From <c>speakers.txt</c>; empty when the model has none.</param>
/// <param name="Problem">Why the model can't be used, or null when it can.</param>
internal sealed record VoiceModel(
    string Key,
    string Directory,
    VoiceModelKind Kind,
    string ModelPath,
    string TokensPath,
    string? VoicesPath,
    IReadOnlyList<string> Lexicons,
    IReadOnlyList<string> RuleFsts,
    IReadOnlyList<string> RuleFars,
    int SpeakerCount,
    IReadOnlyList<string> SpeakerNames,
    string? Culture,
    string? Problem)
{
    public bool IsUsable => Problem is null;

    /// <summary>"en_US-amy-low" for "vits-piper-en_US-amy-low": the folder without the packaging prefix.</summary>
    public string DisplayName => VoiceNames.DisplayName(Key);

    /// <summary>The voices this model can speak with: one per speaker.</summary>
    public IEnumerable<SpeechVoice> Voices()
    {
        if (!IsUsable)
            yield break;

        for (var speaker = 0; speaker < SpeakerCount; speaker++)
            yield return new SpeechVoice(VoiceRef.Format(Key, speaker, SpeakerCount), SpeakerDisplayName(speaker), Culture);
    }

    public string SpeakerDisplayName(int speaker)
    {
        if (SpeakerCount <= 1)
            return DisplayName;

        var name = speaker < SpeakerNames.Count ? SpeakerNames[speaker] : "#" + speaker.ToString(CultureInfo.InvariantCulture);
        return $"{DisplayName} · {name}";
    }
}

/// <summary>
/// A voice id: the model folder, plus "#speaker" for models with several speakers
/// ("kokoro-en-v0_19#3"). Single-speaker ids are the bare folder name.
/// </summary>
internal readonly record struct VoiceRef(string Key, int Speaker)
{
    public static string Format(string key, int speaker, int speakerCount)
        => speakerCount <= 1 ? key : $"{key}#{speaker.ToString(CultureInfo.InvariantCulture)}";

    public static bool TryParse(string? id, out VoiceRef voice)
    {
        voice = default;
        if (string.IsNullOrWhiteSpace(id))
            return false;

        // Folder names may contain '#': only a numeric tail is a speaker
        var hash = id.LastIndexOf('#');
        if (hash > 0
            && int.TryParse(id.AsSpan(hash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var speaker))
        {
            voice = new VoiceRef(id[..hash], speaker);
            return true;
        }

        voice = new VoiceRef(id, 0);
        return true;
    }
}
