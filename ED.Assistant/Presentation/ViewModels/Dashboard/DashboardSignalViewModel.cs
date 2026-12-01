namespace ED.Assistant.Presentation.ViewModels.Dashboard;

public sealed class DashboardSignalViewModel
{
    /// <summary>Badge text, e.g. "Biological", "USS", "Carrier".</summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>Style key used by the Border.signal-badge[Tag=...] selectors.</summary>
    public string Tag { get; init; } = SignalTags.Signal;

    public string Name { get; init; } = string.Empty;

    public string Detail { get; init; } = string.Empty;

    public string Distance { get; init; } = "—";

    public int? ThreatLevel { get; init; }

    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);

    public bool HasThreat => ThreatLevel is not null;

    public bool IsHighThreat => ThreatLevel >= 3;
}

public sealed class RecentEventViewModel
{
    /// <summary>Short event name, e.g. "System Entered".</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>"2 min ago"; computed when the list is built and rebuilt every minute.</summary>
    public string Ago { get; init; } = string.Empty;

    public string FullTime { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public RecentEventKind Kind { get; init; }

    /// <summary>Glyph shown in the event's icon box.</summary>
    public string IconPath => Kind switch
    {
        RecentEventKind.Game => DashboardIcons.Ship,
        RecentEventKind.Scan => DashboardIcons.Scan,
        RecentEventKind.Signals => DashboardIcons.Signals,
        RecentEventKind.Organic => DashboardIcons.Organic,
        _ => DashboardIcons.Location
    };
}

public enum RecentEventKind
{
    System,
    Game,
    Scan,
    Signals,
    Organic
}

/// <summary>Asset paths of the event glyphs (taken from the design, see Assets/UI).</summary>
public static class DashboardIcons
{
    private const string Root = "avares://ED.Assistant/Assets/UI/Icons/";

    public const string Location = Root + "event-location.png";
    public const string Ship = Root + "header-ship.png";
    public const string Scan = Root + "event-scan.png";
    public const string Signals = Root + "card-signals.png";
    public const string Organic = Root + "nav-exobiology.png";
}

public static class SignalTags
{
    // Body signals
    public const string Biological = nameof(Biological);
    public const string Geological = nameof(Geological);
    public const string Human = nameof(Human);
    public const string Thargoid = nameof(Thargoid);
    public const string Guardian = nameof(Guardian);
    public const string Hotspot = nameof(Hotspot);
    public const string Other = nameof(Other);

    // System signals
    public const string Uss = "USS";
    public const string Combat = nameof(Combat);
    public const string Resource = nameof(Resource);
    public const string Station = nameof(Station);
    public const string Carrier = nameof(Carrier);
    public const string Megaship = nameof(Megaship);
    public const string Installation = nameof(Installation);
    public const string Beacon = nameof(Beacon);
    public const string Titan = nameof(Titan);
    public const string Signal = nameof(Signal);
}