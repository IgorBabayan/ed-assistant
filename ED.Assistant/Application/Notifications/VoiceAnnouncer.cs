using System.Diagnostics;
using System.Globalization;
using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Route;
using ED.Assistant.Application.Safety;
using ED.Assistant.Domain.Config;
using ED.Assistant.Domain.Missions;
using ED.Assistant.Domain.Mining;
using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;

namespace ED.Assistant.Application.Notifications;

/// <summary>
/// Speaks what happens in game through the voice chosen in Settings → Voice: biological signals,
/// organic samples (with the colony range to the next one), "clear to sample" once the commander is
/// outside that range, undiscovered systems, first footfalls, unsold data at risk when the hull
/// is low (or just the hull), missions about to expire, motherlodes or valuable asteroids found by
/// prospectors, planets worth mapping, overheating, interdictions and high-gravity approaches.
/// The wording comes from the templates of Settings → Voice. Live journal lines only (the watcher);
/// loading old journals never speaks. Without a text-to-speech plugin <see cref="ISpeechService.Say"/>
/// returns at once, so this costs nothing.
/// </summary>
public sealed class VoiceAnnouncer(ISpeechService speech, Func<VoiceSettings?> settings, IGenusCatalog? catalog = null,
    IUnsoldDataService? unsold = null)
{
    private const int FirstFootfallMultiplier = 5;

    // One announcement per system / body, even if the journal says it twice
    private readonly HashSet<long> _undiscovered = [];
    private readonly HashSet<(long, int)> _footfalls = [];
    private readonly HashSet<(long, int)> _valuableBodies = [];
    private readonly HashSet<(long, int)> _highGravity = [];
    private readonly Lock _lock = new();

    public VoiceAnnouncer(ISpeechService speech) : this(speech, () => null) { }

    public void BiologicalSignals(BioAlert alert, string? systemName)
    {
        var body = SpokenBodyName(alert.BodyName, systemName);
        var signals = alert.Count == 1 ? "1 biological signal" : $"{alert.Count} biological signals";

        speech.Say(alert.Genera is { Length: > 0 } genera
            ? $"{signals} on {body}: {string.Join(", ", genera)}."
            : $"{signals} on {body}.");
    }

    /// <summary>Says one announcement; never throws (a missing catalog only leaves the range unknown).</summary>
    public async Task AnnounceAsync(Announcement announcement, string? systemName)
    {
        try
        {
            switch (announcement)
            {
                case SampleAlert sample:
                    await SampleAsync(sample, systemName);
                    break;

                case UndiscoveredSystemAlert system:
                    lock (_lock)
                    {
                        if (!_undiscovered.Add(system.SystemAddress))
                            return;
                    }

                    Say(VoiceTemplates.UndiscoveredSystem, new Dictionary<string, string>
                    {
                        ["system"] = system.SystemName,
                        ["star"] = system.StarType
                    }, SpeechPriority.High);
                    break;

                case HullDamageAlert hull:
                    var hullText = $"{Math.Round(Math.Clamp(hull.Health, 0, 1) * 100).ToString(CultureInfo.InvariantCulture)} percent";
                    // With something to lose, say what: the value is cached, no database read here
                    if (unsold?.UnsoldOrganicValue is { } value && value > 0)
                    {
                        Say(VoiceTemplates.DataAtRisk, new Dictionary<string, string>
                        {
                            ["hull"] = hullText,
                            ["value"] = SpokenCredits(value)
                        }, SpeechPriority.High);
                    }
                    else
                    {
                        Say(VoiceTemplates.HullLow, new Dictionary<string, string> { ["hull"] = hullText }, SpeechPriority.High);
                    }
                    break;

                case PlayerInterdictionAlert interdiction:
                    Say(VoiceTemplates.PlayerInterdiction, new Dictionary<string, string>
                    {
                        ["interdictor"] = interdiction.Interdictor,
                        ["submitted"] = interdiction.Submitted ? "submitted" : "fought"
                    }, SpeechPriority.High);
                    break;

                case HighGravityAlert gravity:
                    lock (_lock)
                    {
                        // Once per body: orbital cruise in and out of the same planet
                        if (!_highGravity.Add((gravity.SystemAddress, gravity.BodyId)))
                            return;
                    }

                    Say(VoiceTemplates.HighGravity, new Dictionary<string, string>
                    {
                        ["body"] = SpokenBodyName(gravity.BodyName, systemName),
                        ["gravity"] = $"{gravity.Gravity.ToString("0.0", CultureInfo.InvariantCulture)} g",
                        ["system"] = systemName ?? string.Empty
                    }, SpeechPriority.High);
                    break;

                case BodyValueAlert body:
                    lock (_lock)
                    {
                        if (!_valuableBodies.Add((body.SystemAddress, body.BodyId)))
                            return;
                    }

                    Say(VoiceTemplates.ValuableBody, new Dictionary<string, string>
                    {
                        ["body"] = SpokenBodyName(body.BodyName, systemName),
                        ["type"] = body.Kind,
                        ["value"] = SpokenCredits(body.MappedValue),
                        ["discovery"] = body.FirstDiscovery ? "First discovery."
                            : body.AlreadyMapped ? "Already mapped."
                            : "Not mapped yet.",
                        ["system"] = systemName ?? string.Empty
                    }, SpeechPriority.Normal);
                    break;

                case FirstFootfallAlert footfall:
                    lock (_lock)
                    {
                        if (!_footfalls.Add((footfall.SystemAddress, footfall.BodyId)))
                            return;
                    }

                    Say(VoiceTemplates.FirstFootfall, new Dictionary<string, string>
                    {
                        ["body"] = SpokenBodyName(footfall.BodyName, systemName),
                        ["system"] = systemName ?? string.Empty
                    }, SpeechPriority.High);
                    break;

                case ProspectAlert prospect:
                    Prospected(prospect.Prospect);
                    break;
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Announcing {announcement} failed: {ex}");
        }
    }

    /// <summary>
    /// The commander is outside the colony range of every earlier sample of <paramref name="progress"/>.
    /// The range is already known here: no catalog lookup.
    /// </summary>
    public void ClearToSample(SampleProgress progress)
    {
        Say(VoiceTemplates.ClearToSample, new Dictionary<string, string>
        {
            ["species"] = progress.Species,
            ["genus"] = progress.Species.Split(' ', 2)[0],
            ["distance"] = SpokenDistance(progress.ColonyRange),
            ["samples"] = progress.Samples.ToString(CultureInfo.InvariantCulture),
            ["remaining"] = (3 - progress.Samples).ToString(CultureInfo.InvariantCulture)
        }, SpeechPriority.High);
    }

    /// <summary>The fuel of <paramref name="progress"/> doesn't reach the next scoopable star.</summary>
    public void FuelLow(RouteProgress progress)
    {
        Say(VoiceTemplates.FuelLow, new Dictionary<string, string>
        {
            ["fuel"] = (progress.FuelJumps ?? 0).ToString(CultureInfo.InvariantCulture),
            ["scoopable"] = progress.JumpsToScoopable switch
            {
                null => "not on the route",
                1 => "in 1 jump",
                { } jumps => $"in {jumps.ToString(CultureInfo.InvariantCulture)} jumps"
            },
            ["destination"] = progress.Destination.StarSystem,
            ["jumps"] = progress.JumpsLeft.ToString(CultureInfo.InvariantCulture)
        }, SpeechPriority.High);
    }

    /// <summary>A danger the ship's status just showed (see <see cref="ShipSafetyMonitor"/>).</summary>
    public void Warn(SafetyWarning warning)
    {
        var key = warning switch
        {
            SafetyWarning.Overheating => VoiceTemplates.Overheating,
            SafetyWarning.Interdiction => VoiceTemplates.Interdiction,
            _ => VoiceTemplates.FuelQuarter
        };
        Say(key, new Dictionary<string, string>(), SpeechPriority.High);
    }

    /// <summary>A mission has <paramref name="left"/> before it expires.</summary>
    public void MissionExpiring(Mission mission, TimeSpan left)
    {
        Say(VoiceTemplates.MissionExpiring, new Dictionary<string, string>
        {
            ["mission"] = mission.Name,
            ["time"] = SpokenDuration(left),
            ["destination"] = string.IsNullOrWhiteSpace(mission.DestinationSystem) ? "unknown" : mission.DestinationSystem,
            ["reward"] = SpokenCredits(mission.Reward)
        }, SpeechPriority.High);
    }

    // A motherlode is said even when its other materials are dull: cracking it is the point
    private void Prospected(Prospect prospect)
    {
        var values = new Dictionary<string, string>
        {
            ["content"] = string.IsNullOrWhiteSpace(prospect.Content) ? "unknown" : prospect.Content.ToLowerInvariant(),
            ["remaining"] = $"{Math.Round(prospect.Remaining).ToString(CultureInfo.InvariantCulture)} percent"
        };

        if (prospect.HasMotherlode)
        {
            values["material"] = prospect.Motherlode!;
            Say(VoiceTemplates.MiningMotherlode, values, SpeechPriority.High);
            return;
        }

        if (prospect.BestValuable is not { } best)
            return;

        values["material"] = best.Name;
        values["percent"] = $"{Math.Round(best.Percent).ToString(CultureInfo.InvariantCulture)} percent";
        Say(VoiceTemplates.MiningProspect, values, SpeechPriority.Normal);
    }

    /// <summary>"45 minutes", "1 hour 5 minutes", "less than a minute".</summary>
    internal static string SpokenDuration(TimeSpan duration)
    {
        var minutes = (int)Math.Round(Math.Max(0, duration.TotalMinutes));
        if (minutes < 1)
            return "less than a minute";

        var hours = minutes / 60;
        minutes %= 60;
        var parts = new List<string>(2);
        if (hours > 0)
            parts.Add(hours == 1 ? "1 hour" : $"{hours.ToString(CultureInfo.InvariantCulture)} hours");
        if (minutes > 0)
            parts.Add(minutes == 1 ? "1 minute" : $"{minutes.ToString(CultureInfo.InvariantCulture)} minutes");
        return string.Join(' ', parts);
    }

    private async Task SampleAsync(SampleAlert alert, string? systemName)
    {
        var samples = Math.Clamp(alert.Samples, 1, 3);
        var key = samples switch
        {
            1 => VoiceTemplates.FirstSample,
            2 => VoiceTemplates.SecondSample,
            _ => VoiceTemplates.SampleComplete
        };

        // Muted or silenced: skip the catalog lookup too
        var template = VoiceTemplates.SpokenTextOf(settings(), key);
        if (string.IsNullOrWhiteSpace(template))
            return;

        // Seed data: read from the database once, then from memory
        var genus = catalog is null || string.IsNullOrWhiteSpace(alert.SpeciesId)
            ? null
            : (await catalog.GetAllAsync()).FirstOrDefault(g =>
                string.Equals(g.CodexName, alert.SpeciesId, StringComparison.OrdinalIgnoreCase));

        var value = genus is null ? (decimal?)null : genus.Value * (alert.FirstFootfall ? FirstFootfallMultiplier : 1);

        SayTemplate(template,
            new Dictionary<string, string>
            {
                ["species"] = alert.Species,
                ["genus"] = genus?.Name.Split(' ', 2)[0] ?? alert.Species.Split(' ', 2)[0],
                ["distance"] = SpokenDistance(genus?.Distance),
                ["value"] = SpokenCredits(value),
                ["body"] = SpokenBodyName(alert.BodyName, systemName),
                ["system"] = systemName ?? string.Empty,
                ["samples"] = samples.ToString(CultureInfo.InvariantCulture),
                ["remaining"] = (3 - samples).ToString(CultureInfo.InvariantCulture)
            },
            samples >= 3 ? SpeechPriority.High : SpeechPriority.Normal);
    }

    private void Say(string key, IReadOnlyDictionary<string, string> values, SpeechPriority priority) =>
        SayTemplate(VoiceTemplates.SpokenTextOf(settings(), key), values, priority);

    /// <summary>Says <paramref name="template"/>; empty (muted or silenced) says nothing.</summary>
    private void SayTemplate(string template, IReadOnlyDictionary<string, string> values, SpeechPriority priority)
    {
        if (string.IsNullOrWhiteSpace(template))
            return;

        speech.Say(VoiceTemplates.Render(template, values), priority);
    }

    /// <summary>"500 metres"; the colony range of the genus, read by the voice.</summary>
    internal static string SpokenDistance(double? metres) => metres is > 0
        ? $"{metres.Value.ToString("#,0", CultureInfo.InvariantCulture)} metres"
        : "the colony range";

    /// <summary>"19 million credits", "850,000 credits".</summary>
    internal static string SpokenCredits(decimal? credits) => credits switch
    {
        null or <= 0 => "an unknown amount",
        >= 1_000_000_000 => $"{(credits.Value / 1_000_000_000m).ToString("0.#", CultureInfo.InvariantCulture)} billion credits",
        >= 1_000_000 => $"{(credits.Value / 1_000_000m).ToString("0.#", CultureInfo.InvariantCulture)} million credits",
        _ => $"{credits.Value.ToString("#,0", CultureInfo.InvariantCulture)} credits"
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

        return string.IsNullOrWhiteSpace(bodyName) ? "this body" : bodyName;
    }
}
