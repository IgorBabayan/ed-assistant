namespace ED.Assistant.Plugins.Explorer.Data;

/// <summary>What the commander was first to do, as far as the journal can tell.</summary>
public enum DiscoveryKind
{
    /// <summary>Scanned a body nobody had discovered (Scan WasDiscovered false).</summary>
    FirstDiscovery = 1,

    /// <summary>Mapped a body nobody had mapped (WasMapped false, then SAAScanComplete).</summary>
    FirstMapped = 2,

    /// <summary>Walked on a body nobody had walked on (WasFootfalled false, then Disembark).</summary>
    FirstFootfall = 3,

    /// <summary>A codex entry new to the commander in its region (CodexEntry IsNewEntry).</summary>
    Codex = 4
}

/// <summary>One line of the discovery log. Kept forever: it's the commander's record, not unsold data.</summary>
public sealed class ExplorerDiscovery
{
    public int Id { get; set; }

    public DiscoveryKind Kind { get; set; }

    /// <summary>Unique: the same discovery read twice (journals read again) is stored once.</summary>
    public string Key { get; set; } = string.Empty;

    public long SystemAddress { get; set; }
    public string StarSystem { get; set; } = string.Empty;
    public int? BodyId { get; set; }

    /// <summary>The body's name, or the codex entry's ("Stratum Tectonicas - Lime").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>"Earthlike body", "Class K star", or the codex category ("Biology · Stratum").</summary>
    public string Detail { get; set; } = string.Empty;

    /// <summary>Codex entries: the galactic region ("Inner Orion Spur"); empty otherwise.</summary>
    public string Region { get; set; } = string.Empty;

    public DateTime Date { get; set; }

    /// <summary>Codex entries: the voucher paid; 0 otherwise.</summary>
    public long Value { get; set; }
}

/// <summary>Plugin facts kept between runs, by key (e.g. whether the discovery log was built from old journals).</summary>
public sealed class ExplorerMeta
{
    public const string DiscoveriesBackfilled = "DiscoveriesBackfilled";

    /// <summary>Bodies stored before ExplorerBody.IsValuable existed have been flagged.</summary>
    public const string ValuableBackfilled = "ValuableBackfilled";

    /// <summary>Bodies valued with the Beyond 3.3 table have been valued again with the Odyssey formula.</summary>
    public const string ValuesRecalculated = "ValuesRecalculated";

    /// <summary>The latest LoadGame (UTC, round-trip "O"): planets scanned since then are marked "NEW".</summary>
    public const string SessionStart = "SessionStart";

    public static string Format(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    public static DateTime? ParseDate(string? value) =>
        DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind, out var date)
            ? date.ToUniversalTime()
            : null;

    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}
