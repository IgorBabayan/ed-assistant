using System.Text.RegularExpressions;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Voices;

/// <summary>What the folder names of the published models (sherpa-onnx "tts-models" release) tell about a voice.</summary>
internal static partial class VoiceNames
{
    // Longest first: "vits-piper-" before "vits-"
    private static readonly string[] Prefixes = ["vits-piper-", "vits-coqui-", "vits-mimic3-", "vits-mms-", "vits-"];

    public static string DisplayName(string key)
    {
        foreach (var prefix in Prefixes)
        {
            if (key.Length > prefix.Length && key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return key[prefix.Length..];
        }

        return key;
    }

    /// <summary>
    /// "en-US" for "vits-piper-en_US-amy-low", "en" for "kokoro-en-v0_19", null when the name has no language
    /// ("kokoro-multi-lang-v1_0").
    /// </summary>
    public static string? Culture(string key)
    {
        var match = LanguageAndRegion().Match(key);
        if (match.Success)
            return $"{match.Groups["lang"].Value}-{match.Groups["region"].Value}";

        match = LanguageOnly().Match(key);
        return match.Success ? match.Groups["lang"].Value : null;
    }

    [GeneratedRegex(@"(?<![A-Za-z])(?<lang>[a-z]{2,3})[_-](?<region>[A-Z]{2})(?![A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageAndRegion();

    // Only right after the model family, so words like "low" or "amy" are never taken for a language
    [GeneratedRegex(@"^(?:kokoro|kitten|matcha|vits)-(?<lang>[a-z]{2})(?=-|$)", RegexOptions.CultureInvariant)]
    private static partial Regex LanguageOnly();
}
