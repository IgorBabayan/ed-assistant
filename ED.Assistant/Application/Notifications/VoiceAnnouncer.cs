using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;

namespace ED.Assistant.Application.Notifications;

/// <summary>
/// Speaks what happens in game through the voice chosen in Settings → Voice: biological signals
/// found on a body and the progress of organic samples. Live journal lines only (the watcher);
/// loading old journals never speaks. Without a text-to-speech plugin <see cref="ISpeechService.Say"/>
/// returns at once, so this costs nothing.
/// </summary>
public sealed class VoiceAnnouncer(ISpeechService speech)
{
    public void BiologicalSignals(BioAlert alert, string? systemName)
    {
        var body = SpokenBodyName(alert.BodyName, systemName);
        var signals = alert.Count == 1 ? "1 biological signal" : $"{alert.Count} biological signals";

        speech.Say(alert.Genera is { Length: > 0 } genera
            ? $"{signals} on {body}: {string.Join(", ", genera)}."
            : $"{signals} on {body}.");
    }

    public void Sample(SampleAlert alert) => speech.Say(SampleText(alert), alert.Samples >= 3
        ? SpeechPriority.High
        : SpeechPriority.Normal);

    internal static string SampleText(SampleAlert alert) => alert.Samples switch
    {
        1 => $"{alert.Species}. First sample logged, two more to go.",
        2 => $"{alert.Species}. Second sample, one more to go.",
        _ => $"{alert.Species} analysed. All three samples collected."
    };

    /// <summary>
    /// "Byeia Aod ZB-F c11-8 2 a" in system "Byeia Aod ZB-F c11-8" is spoken as "body 2 a":
    /// procedural system names are long and unpronounceable.
    /// </summary>
    internal static string SpokenBodyName(string bodyName, string? systemName)
    {
        if (!string.IsNullOrWhiteSpace(systemName) &&
            bodyName.Length > systemName.Length &&
            bodyName.StartsWith(systemName, StringComparison.OrdinalIgnoreCase))
        {
            return "body " + bodyName[systemName.Length..].Trim();
        }

        return string.IsNullOrWhiteSpace(bodyName) ? "an unknown body" : bodyName;
    }
}
