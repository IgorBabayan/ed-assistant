using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ED.Assistant.Plugins.ExobiologyRoute.Routes;

/// <summary>
/// Reads a Spansh body search: its link (https://spansh.co.uk/bodies/search/{reference}/1), the
/// pages of its API, or a CSV export.
/// </summary>
public static partial class SpanshBodiesFormat
{
    public const string Host = "spansh.co.uk";
    public const string RecallApi = "https://spansh.co.uk/api/bodies/search/recall/";
    public const string SearchApi = "https://spansh.co.uk/api/bodies/search";

    private const string BiologicalSignal = "Biological";

    // CSV columns; only the system and the body are required
    private static readonly string[] SystemColumns = ["System Name", "System"];
    private static readonly string[] BodyColumns = ["Name", "Body Name", "Body", "Planet"];
    private static readonly string[] SignalColumns = ["Biological Signals", "Biological", "Signals"];
    private static readonly string[] GenusColumns = ["Genuses", "Genus"];

    private static readonly char[] SignalSeparators = [';', '|', '}', '\n'];

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex Reference();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>
    /// The saved search of a Spansh body search page ("https://spansh.co.uk/bodies/search/4A29…/1"),
    /// with or without its page number, or a bare search reference.
    /// </summary>
    public static bool TryParseLink(string? text, out string reference)
    {
        reference = string.Empty;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return false;

        if (Reference().IsMatch(text))
        {
            reference = text;
            return true;
        }

        if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var uri) ||
            !(uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + Host, StringComparison.OrdinalIgnoreCase)))
            return false;

        // /bodies/search/{reference}[/{page}]; the API's /api/bodies/search/recall/{reference} too
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var bodies = Array.FindIndex(segments, s => s.Equals("bodies", StringComparison.OrdinalIgnoreCase));
        if (bodies < 0 || bodies + 2 >= segments.Length || !segments[bodies + 1].Equals("search", StringComparison.OrdinalIgnoreCase))
            return false;

        var at = bodies + 2;
        if (segments[at].Equals("recall", StringComparison.OrdinalIgnoreCase))
            at++;
        if (at >= segments.Length || !Reference().IsMatch(segments[at]))
            return false;

        reference = segments[at];
        return true;
    }

    /// <summary>
    /// A recall reply: the saved search to send back for every page, how many bodies match it
    /// (Spansh stops counting at 10,000), and its first results.
    /// </summary>
    public static bool TryParseRecall(ReadOnlyMemory<byte> json, out string search, out int count, out IReadOnlyList<BioPlanet> first, out string error)
    {
        search = string.Empty;
        count = 0;
        first = [];
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("search", out var saved) || saved.ValueKind != JsonValueKind.Object)
            {
                error = "Spansh's reply has no body search in it.";
                return false;
            }

            search = saved.GetRawText();
            count = (int)Math.Min(int.MaxValue, Number(root, "count"));
            first = ReadResults(root);
            error = string.Empty;
            return true;
        }
        catch (JsonException)
        {
            error = "Spansh's reply isn't a body search.";
            return false;
        }
    }

    /// <summary>The planets of one page of results; an empty list when the reply has none.</summary>
    public static IReadOnlyList<BioPlanet> ParsePage(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return ReadResults(document.RootElement);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The saved search asking for page <paramref name="page"/> (0 first) of <paramref name="size"/> bodies.</summary>
    public static string PageRequest(string search, int page, int size)
    {
        var request = JsonNode.Parse(search) as JsonObject ?? new JsonObject();
        request["page"] = page;
        request["size"] = size;
        return request.ToJsonString();
    }

    private static List<BioPlanet> ReadResults(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];

        var planets = new List<BioPlanet>(results.GetArrayLength());
        foreach (var body in results.EnumerateArray())
        {
            if (body.ValueKind != JsonValueKind.Object || Text(body, "name") is not { Length: > 0 } name)
                continue;

            var system = Text(body, "system_name") is { Length: > 0 } s ? s : name;
            planets.Add(new BioPlanet(system, name, BiologicalCount(body), HasGenuses(body)));
        }
        return planets;
    }

    private static int BiologicalCount(JsonElement body)
    {
        if (!body.TryGetProperty("signals", out var signals) || signals.ValueKind != JsonValueKind.Array)
            return 0;

        foreach (var signal in signals.EnumerateArray())
        {
            if (signal.ValueKind == JsonValueKind.Object &&
                string.Equals(Text(signal, "name"), BiologicalSignal, StringComparison.OrdinalIgnoreCase))
                return (int)Number(signal, "count");
        }
        return 0;
    }

    /// <summary>Spansh lists a body's genuses once someone has sampled them: a body with any was collected.</summary>
    private static bool HasGenuses(JsonElement body) =>
        body.TryGetProperty("genuses", out var genuses) && genuses.ValueKind == JsonValueKind.Array && genuses.GetArrayLength() > 0;

    /// <summary>
    /// A CSV of a body search. "System Name" and the body's "Name" are required. The biological
    /// signals and the genuses are read when the export has those columns; without "Genuses" the
    /// route can't tell sampled planets (<see cref="BioRoute.KnowsCollected"/>). The same body twice is one.
    /// </summary>
    public static bool TryParseCsv(string text, out IReadOnlyList<BioPlanet> planets, out bool knowsCollected, out string error)
    {
        planets = [];
        knowsCollected = false;

        var rows = ReadCsv(text.TrimStart('﻿'));
        if (rows.Count == 0)
        {
            error = "The file is empty.";
            return false;
        }

        var header = rows[0].Select(h => h.Trim()).ToArray();
        var system = FirstColumn(header, SystemColumns);
        var body = FirstColumn(header, BodyColumns);
        if (system < 0 || body < 0)
        {
            error = "Not a Spansh body search: the file needs \"System Name\" and \"Name\" columns.";
            return false;
        }

        var signals = FirstColumn(header, SignalColumns);
        var genuses = FirstColumn(header, GenusColumns);
        knowsCollected = genuses >= 0;

        var list = new List<BioPlanet>(rows.Count - 1);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.Skip(1))
        {
            var systemName = Cell(row, system);
            var bodyName = Cell(row, body);
            if (systemName.Length == 0 || bodyName.Length == 0 || !seen.Add(bodyName))
                continue;

            list.Add(new BioPlanet(systemName, bodyName, ParseSignals(Cell(row, signals)), genuses >= 0 && ParseGenuses(Cell(row, genuses))));
        }

        if (list.Count == 0)
        {
            error = "The file has no planets.";
            return false;
        }

        planets = list;
        error = string.Empty;
        return true;
    }

    /// <summary>
    /// "2" (a biological signals column), or a signals list: "Biological: 2; Human: 5",
    /// "Biological (2)", [{"count":2,"name":"Biological"}]. 0 when it has no biological signal.
    /// </summary>
    internal static int ParseSignals(string cell)
    {
        if (cell.Length == 0)
            return 0;
        if (int.TryParse(cell, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
            return Math.Max(0, count);

        foreach (var part in cell.Split(SignalSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Contains(BiologicalSignal, StringComparison.OrdinalIgnoreCase) &&
                Digits().Match(part) is { Success: true } number &&
                int.TryParse(number.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                return count;
        }
        return 0;
    }

    /// <summary>Any genus listed ("Bacterial, Stratum", a JSON list…) means the planet was sampled.</summary>
    internal static bool ParseGenuses(string cell)
    {
        var value = cell.Trim('[', ']', '{', '}', '"', ' ');
        return value.Length > 0 &&
               !value.Equals("null", StringComparison.OrdinalIgnoreCase) &&
               !value.Equals("none", StringComparison.OrdinalIgnoreCase) &&
               !value.Equals("0", StringComparison.Ordinal);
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

    private static int FirstColumn(string[] header, string[] names)
    {
        foreach (var name in names)
        {
            var index = Array.FindIndex(header, h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                return index;
        }
        return -1;
    }

    private static string Cell(string[] row, int index) => index >= 0 && index < row.Length ? row[index].Trim() : string.Empty;

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Number(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? (long)Math.Round(number)
            : 0;
}
