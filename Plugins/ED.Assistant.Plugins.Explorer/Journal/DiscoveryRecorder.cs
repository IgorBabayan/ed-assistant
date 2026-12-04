using System.Globalization;
using System.Text.Json;
using ED.Assistant.Plugins.Explorer.Data;

namespace ED.Assistant.Plugins.Explorer.Journal;

/// <summary>
/// Turns journal lines into discovery log entries: first discoveries (Scan), first mapped bodies
/// (SAAScanComplete after a scan saying nobody mapped it), first footfalls (Disembark on a body
/// nobody walked on) and codex entries new to the commander. Every entry has a unique key and the
/// keys already stored are known, so reading the same journals again records nothing twice.
/// </summary>
internal sealed class DiscoveryRecorder
{
    // Cheap filter before parsing JSON: most journal lines are irrelevant here
    private static readonly string[] Markers =
    [
        "\"Scan\"", "SAAScanComplete", "\"Disembark\"", "CodexEntry", "FSDJump", "\"Location\"", "CarrierJump"
    ];

    private static readonly HashSet<string> Events = new(StringComparer.Ordinal)
    {
        "Scan", "SAAScanComplete", "Disembark", "CodexEntry", "FSDJump", "Location", "CarrierJump"
    };

    private readonly HashSet<string> _keys;
    private readonly List<ExplorerDiscovery> _new = [];

    // Scans since the last jump: the mapping and footfall flags come from them. Keyed by system too,
    // so a run that starts mid-session (no Location yet) still pairs a scan with its mapping
    private readonly Dictionary<(long System, int Body), ScannedBody> _scans = new();
    private long? _systemAddress;
    private string _systemName = string.Empty;

    private sealed record ScannedBody(string System, string Name, string Detail, bool WasMapped, bool WasFootfalled);

    public DiscoveryRecorder(IEnumerable<string> knownKeys) => _keys = new HashSet<string>(knownKeys, StringComparer.Ordinal);

    public int PendingChanges => _new.Count;

    /// <summary>The entries found since the last call; they count as known from now on.</summary>
    public IReadOnlyList<ExplorerDiscovery> TakeNew()
    {
        var found = _new.ToList();
        _new.Clear();
        return found;
    }

    /// <summary>Keys stored by someone else (the one-time backfill): never recorded here again.</summary>
    public void Remember(IEnumerable<string> keys) => _keys.UnionWith(keys);

    /// <summary>A line read from a journal file: a substring check stands in for its event name.</summary>
    public void Apply(string line)
    {
        if (!Markers.Any(m => line.Contains(m, StringComparison.Ordinal)))
            return;

        ApplyParsed(line);
    }

    /// <summary>A line whose event name the host already read: other events cost one set lookup.</summary>
    public void Apply(string eventName, string line)
    {
        if (Events.Contains(eventName))
            ApplyParsed(line);
    }

    internal static string KeyOf(DiscoveryKind kind, long systemAddress, int bodyId) =>
        $"{(int)kind}:{systemAddress.ToString(CultureInfo.InvariantCulture)}:{bodyId.ToString(CultureInfo.InvariantCulture)}";

    internal static string CodexKey(long entryId, string region) =>
        $"{(int)DiscoveryKind.Codex}:{entryId.ToString(CultureInfo.InvariantCulture)}:{region}";

    private void ApplyParsed(string line)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Str(root, "event") is not { } name ||
                Date(root, "timestamp") is not { } timestamp)
                return;

            switch (name)
            {
                case "FSDJump":
                case "Location":
                case "CarrierJump":
                    OnArrived(root);
                    break;
                case "Scan":
                    OnScan(root, timestamp);
                    break;
                case "SAAScanComplete":
                    OnMapped(root, timestamp);
                    break;
                case "Disembark":
                    OnDisembark(root, timestamp);
                    break;
                case "CodexEntry":
                    OnCodex(root, timestamp);
                    break;
            }
        }
    }

    private void OnArrived(JsonElement root)
    {
        var address = Long(root, "SystemAddress");
        if (address != _systemAddress)
            _scans.Clear();
        _systemAddress = address ?? _systemAddress;
        _systemName = Str(root, "StarSystem") ?? _systemName;
    }

    private void OnScan(JsonElement root, DateTime timestamp)
    {
        // Nav beacon data is not the commander's own discovery
        if (Str(root, "ScanType") == "NavBeaconDetail" || Int(root, "BodyID") is not { } bodyId)
            return;

        var systemAddress = Long(root, "SystemAddress") ?? _systemAddress;
        if (systemAddress is null)
            return;

        var detail = Detail(root);
        // Belt clusters and rings have neither a planet class nor a star type
        if (detail.Length == 0)
            return;

        var bodyName = Str(root, "BodyName") ?? string.Empty;
        var system = Str(root, "StarSystem") ?? (systemAddress == _systemAddress ? _systemName : string.Empty);
        // Missing flags (very old journals) count as "someone was there": never claim too much
        var wasDiscovered = Bool(root, "WasDiscovered") ?? true;

        _scans[(systemAddress.Value, bodyId)] =
            new ScannedBody(system, bodyName, detail, Bool(root, "WasMapped") ?? true, Bool(root, "WasFootfalled") ?? true);

        if (!wasDiscovered)
            Add(DiscoveryKind.FirstDiscovery, systemAddress.Value, system, bodyId, bodyName, detail, timestamp);
    }

    private void OnMapped(JsonElement root, DateTime timestamp)
    {
        if (Long(root, "SystemAddress") is not { } systemAddress || Int(root, "BodyID") is not { } bodyId ||
            !_scans.TryGetValue((systemAddress, bodyId), out var scan) || scan.WasMapped)
            return;

        Add(DiscoveryKind.FirstMapped, systemAddress, scan.System, bodyId, scan.Name, scan.Detail, timestamp);
    }

    private void OnDisembark(JsonElement root, DateTime timestamp)
    {
        if (Bool(root, "OnPlanet") != true || Bool(root, "OnStation") == true ||
            Long(root, "SystemAddress") is not { } systemAddress || Int(root, "BodyID") is not { } bodyId ||
            !_scans.TryGetValue((systemAddress, bodyId), out var scan) || scan.WasFootfalled)
            return;

        Add(DiscoveryKind.FirstFootfall, systemAddress, scan.System, bodyId, scan.Name, scan.Detail, timestamp);
    }

    private void OnCodex(JsonElement root, DateTime timestamp)
    {
        // Only entries new to the commander: the codex itself lists every sighting
        if (Bool(root, "IsNewEntry") != true || Long(root, "EntryID") is not { } entryId)
            return;

        var region = Str(root, "Region_Localised") ?? Str(root, "Region") ?? string.Empty;
        var key = CodexKey(entryId, region);
        if (!_keys.Add(key))
            return;

        var category = Str(root, "Category_Localised") ?? Str(root, "Category") ?? string.Empty;
        var subCategory = Str(root, "SubCategory_Localised") ?? Str(root, "SubCategory") ?? string.Empty;
        _new.Add(new ExplorerDiscovery
        {
            Kind = DiscoveryKind.Codex,
            Key = key,
            SystemAddress = Long(root, "SystemAddress") ?? _systemAddress ?? 0,
            StarSystem = Str(root, "System") ?? _systemName,
            BodyId = Int(root, "BodyID"),
            Name = Str(root, "Name_Localised") ?? Str(root, "Name") ?? "Codex entry",
            Detail = string.Join(" · ", new[] { category, subCategory }.Where(s => s.Length > 0)),
            Region = region,
            Date = timestamp,
            Value = Math.Max(0, Long(root, "VoucherAmount") ?? 0)
        });
    }

    private void Add(DiscoveryKind kind, long systemAddress, string system, int bodyId, string bodyName, string detail, DateTime date)
    {
        var key = KeyOf(kind, systemAddress, bodyId);
        if (!_keys.Add(key))
            return;

        _new.Add(new ExplorerDiscovery
        {
            Kind = kind,
            Key = key,
            SystemAddress = systemAddress,
            StarSystem = system,
            BodyId = bodyId,
            Name = bodyName,
            Detail = detail,
            Region = string.Empty,
            Date = date
        });
    }

    /// <summary>"Earthlike body (terraformable)", "Class K star"; empty for belts and rings.</summary>
    private static string Detail(JsonElement root)
    {
        if (Str(root, "PlanetClass") is { Length: > 0 } planetClass)
            return Str(root, "TerraformState") is "Terraformable" or "Terraforming" ? planetClass + " (terraformable)" : planetClass;
        return Str(root, "StarType") is { Length: > 0 } starType ? $"Class {starType} star" : string.Empty;
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static long? Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var r) ? r : null;

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var r) ? r : null;

    private static bool? Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v)
            ? v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null }
            : null;

    private static DateTime? Date(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.TryGetDateTime(out var d)
            ? d.ToUniversalTime()
            : null;
}
