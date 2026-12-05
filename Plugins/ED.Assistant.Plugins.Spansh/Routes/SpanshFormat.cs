using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ED.Assistant.Plugins.Spansh.Routes;

/// <summary>Reads a route from Spansh: a results link, the results JSON of its API, or a CSV export.</summary>
public static partial class SpanshFormat
{
    public const string Host = "spansh.co.uk";
    public const string ResultsApi = "https://spansh.co.uk/api/results/";

    // Columns of Spansh's CSV exports; only "System Name" is required
    private static readonly string[] SystemColumns = ["System Name", "system"];
    private const string JumpsColumn = "Jumps";
    // Fleet carrier exports count down the jumps still to go instead
    private const string JumpsLeftColumn = "Jumps Left";
    private const string BodyColumn = "Body Name";
    private const string SubtypeColumn = "Body Subtype";
    private const string SpeciesColumn = "Landmark Subtype";
    private const string ScanValueColumn = "Estimated Scan Value";
    private const string MappingValueColumn = "Estimated Mapping Value";
    private const string LandmarkValueColumn = "Landmark Value";
    private static readonly string[] ValueColumns = [MappingValueColumn, ScanValueColumn, LandmarkValueColumn, "Value"];

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex JobId();

    /// <summary>
    /// The job of a Spansh results page ("https://spansh.co.uk/riches/results/9B0B…?…"), of its API
    /// link, or a bare job id. <paramref name="kind"/> is what the page's path says.
    /// </summary>
    public static bool TryParseLink(string? text, out string job, out ExpeditionKind kind)
    {
        job = string.Empty;
        kind = ExpeditionKind.Route;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return false;

        if (JobId().IsMatch(text))
        {
            job = text;
            return true;
        }

        if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var uri) ||
            !(uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + Host, StringComparison.OrdinalIgnoreCase)))
            return false;

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var results = Array.FindIndex(segments, s => s.Equals("results", StringComparison.OrdinalIgnoreCase));
        if (results < 0 || results + 1 >= segments.Length || !JobId().IsMatch(segments[results + 1]))
            return false;

        job = segments[results + 1];
        kind = results > 0 ? KindOfPath(segments[results - 1]) : ExpeditionKind.Route;
        return true;
    }

    private static ExpeditionKind KindOfPath(string segment) => segment.ToLowerInvariant() switch
    {
        "riches" or "ammonia" or "earth" or "metal" => ExpeditionKind.RoadToRiches,
        "exobiology" => ExpeditionKind.Exobiology,
        _ => ExpeditionKind.Route
    };

    /// <summary>
    /// A results reply: <c>{"result": …}</c> (or the result itself). Road to Riches and Exomastery
    /// results are a list of systems with their bodies; neutron and galaxy routes an object with
    /// <c>system_jumps</c>.
    /// </summary>
    public static bool TryParseResults(string json, ExpeditionKind hint, out ExpeditionKind kind,
        out IReadOnlyList<ExpeditionStop> stops, out string error)
    {
        kind = hint;
        stops = [];
        try
        {
            using var document = JsonDocument.Parse(json);
            var result = document.RootElement;
            if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("result", out var inner))
                result = inner;

            List<ExpeditionStop> list;
            if (result.ValueKind == JsonValueKind.Array)
            {
                list = ReadSystems(result, out var hasBodies, out var hasSpecies);
                kind = hasSpecies ? ExpeditionKind.Exobiology : hasBodies ? ExpeditionKind.RoadToRiches : hint;
            }
            else if (result.ValueKind == JsonValueKind.Object &&
                     (result.TryGetProperty("system_jumps", out var jumps) || result.TryGetProperty("jumps", out jumps)) &&
                     jumps.ValueKind == JsonValueKind.Array)
            {
                list = ReadJumps(jumps);
                kind = ExpeditionKind.Route;
            }
            else
            {
                error = "Spansh's reply has no route in it.";
                return false;
            }

            if (list.Count == 0)
            {
                error = "The Spansh route has no systems.";
                return false;
            }

            stops = list;
            error = string.Empty;
            return true;
        }
        catch (JsonException)
        {
            error = "Spansh's reply isn't a route.";
            return false;
        }
    }

    private static List<ExpeditionStop> ReadSystems(JsonElement systems, out bool hasBodies, out bool hasSpecies)
    {
        hasBodies = hasSpecies = false;
        var stops = new List<ExpeditionStop>();
        foreach (var system in systems.EnumerateArray())
        {
            if (system.ValueKind != JsonValueKind.Object || Text(system, "name") is not { Length: > 0 } name)
                continue;

            var bodies = new List<ExpeditionBody>();
            if (system.TryGetProperty("bodies", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var body in list.EnumerateArray())
                {
                    if (body.ValueKind != JsonValueKind.Object)
                        continue;

                    // Exomastery: the species found on the body, most valuable first
                    var species = new List<(string Name, long Value)>();
                    if (body.TryGetProperty("landmarks", out var landmarks) && landmarks.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var landmark in landmarks.EnumerateArray())
                        {
                            if (landmark.ValueKind == JsonValueKind.Object && Text(landmark, "subtype") is { Length: > 0 } subtype)
                                species.Add((subtype, Number(landmark, "value")));
                        }
                    }

                    long value;
                    if (species.Count > 0)
                    {
                        hasSpecies = true;
                        value = Number(body, "landmark_value") is > 0 and var total ? total : species.Sum(s => s.Value);
                    }
                    else
                    {
                        value = Number(body, "estimated_mapping_value") is > 0 and var mapped ? mapped : Number(body, "estimated_scan_value");
                    }

                    hasBodies = true;
                    bodies.Add(new ExpeditionBody(Text(body, "name") ?? string.Empty, Text(body, "subtype") ?? string.Empty, value,
                        string.Join(", ", species.OrderByDescending(s => s.Value).Select(s => s.Name).Distinct())));
                }
            }

            stops.Add(new ExpeditionStop(name, (int)Number(system, "jumps"), bodies));
        }
        return stops;
    }

    /// <summary>
    /// Neutron routes give the jumps to each waypoint ("jumps"). Fleet carrier and exact routes have
    /// no such field: every entry is one jump from the one before, the first is the start.
    /// </summary>
    private static List<ExpeditionStop> ReadJumps(JsonElement jumps)
    {
        var stops = new List<ExpeditionStop>();
        foreach (var jump in jumps.EnumerateArray())
        {
            if (jump.ValueKind != JsonValueKind.Object || (Text(jump, "system") ?? Text(jump, "name")) is not { Length: > 0 } name)
                continue;

            var count = jump.TryGetProperty("jumps", out _) ? (int)Number(jump, "jumps") : stops.Count == 0 ? 0 : 1;
            stops.Add(new ExpeditionStop(name, count, []));
        }
        return stops;
    }

    /// <summary>
    /// A plain route saved before carrier routes counted their jumps: every stop after the start at
    /// 0 jumps, which no plotted route has. Each stop is one jump then (a fleet carrier route);
    /// any other route comes back as it is, without a copy.
    /// </summary>
    public static IReadOnlyList<ExpeditionStop> RepairCarrierJumps(ExpeditionKind kind, IReadOnlyList<ExpeditionStop> stops)
    {
        if (kind != ExpeditionKind.Route || stops.Count < 2)
            return stops;
        for (var i = 1; i < stops.Count; i++)
            if (stops[i].Jumps != 0)
                return stops;

        var repaired = new ExpeditionStop[stops.Count];
        repaired[0] = stops[0];
        for (var i = 1; i < stops.Count; i++)
            repaired[i] = stops[i] with { Jumps = 1 };
        return repaired;
    }

    /// <summary>
    /// A CSV export. Only the "System Name" column is required: Road to Riches, Exomastery,
    /// neutron and other exports differ in the rest. Rows of the same system in a row are one stop
    /// (Road to Riches writes a row per body); the same body twice is one body (a row per species).
    /// </summary>
    public static bool TryParseCsv(string text, out ExpeditionKind kind, out IReadOnlyList<ExpeditionStop> stops, out string error)
    {
        kind = ExpeditionKind.Route;
        stops = [];

        var rows = ReadCsv(text.TrimStart('﻿'));
        if (rows.Count == 0)
        {
            error = "The file is empty.";
            return false;
        }

        var header = rows[0].Select(h => h.Trim()).ToArray();
        var system = SystemColumns.Select(c => Column(header, c)).FirstOrDefault(i => i >= 0, -1);
        if (system < 0)
        {
            error = "Not a Spansh route: the file has no \"System Name\" column.";
            return false;
        }

        var jumps = Column(header, JumpsColumn);
        var jumpsLeft = jumps < 0 ? Column(header, JumpsLeftColumn) : -1;
        long? previousLeft = null;
        var body = Column(header, BodyColumn);
        var subtype = Column(header, SubtypeColumn);
        var species = Column(header, SpeciesColumn);
        var values = ValueColumns.Select(c => Column(header, c)).Where(i => i >= 0).ToArray();
        kind = Column(header, ScanValueColumn) >= 0 || Column(header, MappingValueColumn) >= 0 ? ExpeditionKind.RoadToRiches
            : species >= 0 || Column(header, LandmarkValueColumn) >= 0 ? ExpeditionKind.Exobiology
            : ExpeditionKind.Route;

        var list = new List<ExpeditionStop>();
        string? current = null;
        var currentJumps = 0;
        var bodies = new List<ExpeditionBody>();
        foreach (var row in rows.Skip(1))
        {
            var name = Cell(row, system);
            if (name.Length == 0)
                continue;

            if (!string.Equals(name, current, StringComparison.OrdinalIgnoreCase))
            {
                Flush();
                current = name;
                currentJumps = jumpsLeft < 0 ? (int)Parse(Cell(row, jumps)) : JumpsFromLeft(Parse(Cell(row, jumpsLeft)));
                bodies = [];
            }

            var bodyName = Cell(row, body);
            if (bodyName.Length == 0)
                continue;

            // The first non-zero value: mapping, scan, then species value
            var value = values.Select(i => Parse(Cell(row, i))).FirstOrDefault(v => v > 0);
            var bodySpecies = Cell(row, species);
            var known = bodies.FindIndex(b => string.Equals(b.Name, bodyName, StringComparison.OrdinalIgnoreCase));
            if (known < 0)
            {
                bodies.Add(new ExpeditionBody(bodyName, Cell(row, subtype), value, bodySpecies));
            }
            else
            {
                var merged = bodies[known];
                bodies[known] = merged with
                {
                    Value = merged.Value + value,
                    Species = string.Join(", ", new[] { merged.Species, bodySpecies }.Where(s => s.Length > 0).Distinct())
                };
            }
        }
        Flush();

        if (list.Count == 0)
        {
            error = "The file has no systems.";
            return false;
        }

        stops = list;
        error = string.Empty;
        return true;

        void Flush()
        {
            if (current is not null)
                list.Add(new ExpeditionStop(current, currentJumps, bodies));
        }

        // "Jumps Left" 94, 93, … → 0 at the start, then the drop since the previous stop
        int JumpsFromLeft(long left)
        {
            var count = previousLeft is { } before ? (int)Math.Max(0, before - left) : 0;
            previousLeft = left;
            return count;
        }
    }

    /// <summary>RFC 4180: quoted fields may hold commas, quotes ("") and line breaks.</summary>
    internal static List<string[]> ReadCsv(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                    field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                    quoted = false;
                continue;
            }

            switch (c)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    row.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    EndRow();
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }
        EndRow();
        return rows;

        void EndRow()
        {
            row.Add(field.ToString());
            field.Clear();
            // A blank line is no row
            if (row.Count > 1 || row[0].Length > 0)
                rows.Add([.. row]);
            row = [];
        }
    }

    private static int Column(string[] header, string name) =>
        Array.FindIndex(header, h => h.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string Cell(string[] row, int index) => index >= 0 && index < row.Length ? row[index].Trim() : string.Empty;

    /// <summary>"1234", "1234.5", "1,234" (a thousands separator in a quoted cell); 0 when not a number.</summary>
    private static long Parse(string text) =>
        double.TryParse(text.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? (long)Math.Round(value)
            : 0;

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Number(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? (long)Math.Round(number)
            : 0;
}
