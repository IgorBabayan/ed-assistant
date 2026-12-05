using System.Text.RegularExpressions;

namespace ED.Assistant.Domain.Config;

/// <summary>Groups of Settings → Voice, in the order they are listed.</summary>
public enum VoiceTemplateCategory
{
    Exobiology,
    Exploration,
    Navigation,
    General
}

/// <summary>One announcement the commander can reword in Settings → Voice.</summary>
/// <param name="Key">Stored in <see cref="VoiceSettings.Templates"/>.</param>
/// <param name="Category">The group it is listed under.</param>
/// <param name="Placeholders">The {names} the text can use.</param>
/// <param name="Example">Values used by the Test button.</param>
public sealed record VoiceTemplate(
    string Key,
    VoiceTemplateCategory Category,
    string Title,
    string Description,
    string Default,
    IReadOnlyList<string> Placeholders,
    IReadOnlyDictionary<string, string> Example);

/// <summary>
/// The announcements spoken in game and their default wording. A saved text replaces the default;
/// an empty one silences the announcement.
/// </summary>
public static partial class VoiceTemplates
{
    public const string FirstSample = "SampleFirst";
    public const string SecondSample = "SampleSecond";
    public const string SampleComplete = "SampleComplete";
    public const string ClearToSample = "ClearToSample";
    public const string FuelLow = "FuelLow";
    public const string DataAtRisk = "DataAtRisk";
    public const string UndiscoveredSystem = "UndiscoveredSystem";
    public const string FirstFootfall = "FirstFootfall";
    public const string MissionExpiring = "MissionExpiring";
    public const string MiningMotherlode = "MiningMotherlode";
    public const string MiningProspect = "MiningProspect";
    public const string ValuableBody = "ValuableBody";
    public const string Overheating = "Overheating";
    public const string Interdiction = "Interdiction";
    public const string PlayerInterdiction = "PlayerInterdiction";
    public const string FuelQuarter = "FuelQuarter";
    public const string HullLow = "HullLow";
    public const string HighGravity = "HighGravity";

    private static readonly string[] SamplePlaceholders = ["species", "genus", "distance", "value", "body", "system", "samples", "remaining"];

    private static readonly Dictionary<string, string> SampleExample = new()
    {
        ["species"] = "Stratum Tectonicas",
        ["genus"] = "Stratum",
        ["distance"] = "500 metres",
        ["value"] = "95 million credits",
        ["body"] = "body 2 a",
        ["system"] = "Byeia Aod ZB-F c11-8",
        ["samples"] = "1",
        ["remaining"] = "2"
    };

    public static IReadOnlyList<VoiceTemplate> All { get; } =
    [
        new(FirstSample, VoiceTemplateCategory.Exobiology, "First sample",
            "The first of three samples of a species. {distance} is how far apart the next sample must be (the colony range).",
            "{species}. First sample logged. Take the next one at least {distance} away.",
            SamplePlaceholders, SampleExample),
        new(SecondSample, VoiceTemplateCategory.Exobiology, "Second sample",
            "The second sample: one more, again outside the colony range.",
            "{species}. Second sample. One more, at least {distance} away.",
            SamplePlaceholders, new Dictionary<string, string>(SampleExample) { ["samples"] = "2", ["remaining"] = "1" }),
        new(SampleComplete, VoiceTemplateCategory.Exobiology, "Species collected",
            "The third sample: the species is analysed. {value} includes the first footfall bonus.",
            "{species} analysed. All three samples collected, worth {value}.",
            SamplePlaceholders, new Dictionary<string, string>(SampleExample) { ["samples"] = "3", ["remaining"] = "0" }),
        new(ClearToSample, VoiceTemplateCategory.Exobiology, "Clear to sample",
            "You walked or drove outside the colony range of every earlier sample: the next sample counts.",
            "Clear to sample {species}.",
            ["species", "genus", "distance", "samples", "remaining"],
            new Dictionary<string, string>
            {
                ["species"] = "Stratum Tectonicas",
                ["genus"] = "Stratum",
                ["distance"] = "500 metres",
                ["samples"] = "1",
                ["remaining"] = "2"
            }),
        new(DataAtRisk, VoiceTemplateCategory.Exobiology, "Unsold data at risk",
            "The hull dropped to half or less while you carry unsold organic data: a death would lose it.",
            "Hull at {hull}. {value} of unsold organic data on board.",
            ["hull", "value"],
            new Dictionary<string, string>
            {
                ["hull"] = "40 percent",
                ["value"] = "120 million credits"
            }),
        new(FuelLow, VoiceTemplateCategory.Navigation, "Low fuel on route",
            "At your recent fuel use, the tank runs dry before the next scoopable star on the plotted route.",
            "Low fuel. Enough for {fuel} jumps, next scoopable star {scoopable}.",
            ["fuel", "scoopable", "destination", "jumps"],
            new Dictionary<string, string>
            {
                ["fuel"] = "2",
                ["scoopable"] = "in 4 jumps",
                ["destination"] = "Colonia",
                ["jumps"] = "23"
            }),
        new(UndiscoveredSystem, VoiceTemplateCategory.Exploration, "Undiscovered system",
            "Arrived in a system nobody has discovered before.",
            "Undiscovered system. {system} has never been visited.",
            ["system", "star"],
            new Dictionary<string, string> { ["system"] = "Byeia Aod ZB-F c11-8", ["star"] = "M" }),
        new(FirstFootfall, VoiceTemplateCategory.Exobiology, "First footfall",
            "Stepped onto a body nobody has walked on before.",
            "First footfall on {body}. Biological samples here are worth five times more.",
            ["body", "system"],
            new Dictionary<string, string> { ["body"] = "body 2 a", ["system"] = "Byeia Aod ZB-F c11-8" }),
        new(MissionExpiring, VoiceTemplateCategory.General, "Mission expiring",
            "An active mission has an hour or less left; said once per mission.",
            "{mission} expires in {time}. Destination {destination}.",
            ["mission", "time", "destination", "reward"],
            new Dictionary<string, string>
            {
                ["mission"] = "Deliver 12 units of Gold",
                ["time"] = "45 minutes",
                ["destination"] = "Sol",
                ["reward"] = "1.2 million credits"
            }),
        new(MiningMotherlode, VoiceTemplateCategory.Exploration, "Motherlode found",
            "A prospector limpet found an asteroid with a core to crack.",
            "Motherlode. {material} core, material content {content}.",
            ["material", "content", "remaining"],
            new Dictionary<string, string> { ["material"] = "Alexandrite", ["content"] = "high", ["remaining"] = "100 percent" }),
        new(MiningProspect, VoiceTemplateCategory.Exploration, "Valuable asteroid",
            "A prospector limpet found a valuable material (platinum, painite, low temperature diamonds...) at 15 percent or more.",
            "{material} {percent}. Material content {content}.",
            ["material", "percent", "content", "remaining"],
            new Dictionary<string, string>
            {
                ["material"] = "Platinum",
                ["percent"] = "32 percent",
                ["content"] = "high",
                ["remaining"] = "100 percent"
            }),
        new(ValuableBody, VoiceTemplateCategory.Exploration, "Valuable planet",
            "A scanned planet worth mapping: Earth-like, water or ammonia world, terraformable, or worth a million credits or more mapped. Values are estimates.",
            "{body}, {type}. About {value} if mapped. {discovery}",
            ["body", "type", "value", "discovery", "system"],
            new Dictionary<string, string>
            {
                ["body"] = "body 2 a",
                ["type"] = "Earth-like world",
                ["value"] = "4.4 million credits",
                ["discovery"] = "First discovery.",
                ["system"] = "Byeia Aod ZB-F c11-8"
            }),
        new(Overheating, VoiceTemplateCategory.General, "Overheating",
            "The ship's heat went over 100 percent: modules are taking damage. At most once a minute.",
            "Warning: overheating.",
            [],
            new Dictionary<string, string>()),
        new(Interdiction, VoiceTemplateCategory.Navigation, "Interdiction attempt",
            "Another ship is trying to pull you out of supercruise.",
            "Interdiction attempt.",
            [],
            new Dictionary<string, string>()),
        new(PlayerInterdiction, VoiceTemplateCategory.Navigation, "Player interdiction",
            "Another commander, not an NPC, interdicted you: they may be back.",
            "Interdicted by commander {interdictor}.",
            ["interdictor", "submitted"],
            new Dictionary<string, string> { ["interdictor"] = "Jameson", ["submitted"] = "submitted" }),
        new(FuelQuarter, VoiceTemplateCategory.Navigation, "Fuel below a quarter",
            "The main tank dropped below 25 percent with no route plotted (on a route, the low fuel warning knows the next scoopable star).",
            "Fuel below 25 percent.",
            [],
            new Dictionary<string, string>()),
        new(HullLow, VoiceTemplateCategory.General, "Hull damage",
            "The hull dropped to half or less (with unsold organic data on board, the data at risk warning is said instead).",
            "Hull at {hull}.",
            ["hull"],
            new Dictionary<string, string> { ["hull"] = "40 percent" }),
        new(HighGravity, VoiceTemplateCategory.Navigation, "High gravity",
            "Approaching a body with 1.5 g or more surface gravity: land slowly, it's easy to crash.",
            "High gravity. {body} is {gravity}.",
            ["body", "gravity", "system"],
            new Dictionary<string, string> { ["body"] = "body 2 a", ["gravity"] = "2.4 g", ["system"] = "Byeia Aod ZB-F c11-8" })
    ];

    public static VoiceTemplate Get(string key) => All.First(t => t.Key == key);

    /// <summary>How a category is titled in Settings → Voice.</summary>
    public static string TitleOf(VoiceTemplateCategory category) => category switch
    {
        VoiceTemplateCategory.Exobiology => "Exobiology",
        VoiceTemplateCategory.Exploration => "Exploration & Mining",
        VoiceTemplateCategory.Navigation => "Navigation & Flight",
        _ => "General"
    };

    /// <summary>The saved wording of <paramref name="key"/>, or its default. Empty means "don't say it".</summary>
    public static string TextOf(VoiceSettings? settings, string key) =>
        settings?.Templates is { } saved && saved.TryGetValue(key, out var text) ? text ?? string.Empty : Get(key).Default;

    /// <summary>True when <paramref name="key"/> is turned off in Settings → Voice.</summary>
    public static bool IsMuted(VoiceSettings? settings, string key) =>
        settings?.MutedAnnouncements is { Count: > 0 } muted && muted.Contains(key, StringComparer.Ordinal);

    /// <summary>The wording to say, or empty when the announcement is muted or silenced.</summary>
    public static string SpokenTextOf(VoiceSettings? settings, string key) =>
        IsMuted(settings, key) ? string.Empty : TextOf(settings, key);

    /// <summary>Replaces {name} with its value (any case). Unknown names are left as they are.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> values) =>
        Placeholder().Replace(template, match =>
            values.TryGetValue(match.Groups[1].Value.ToLowerInvariant(), out var value) ? value : match.Value).Trim();

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
