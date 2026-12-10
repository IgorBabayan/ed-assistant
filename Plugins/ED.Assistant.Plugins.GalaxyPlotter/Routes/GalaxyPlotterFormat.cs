using System.Text.Json;
using System.Text.RegularExpressions;

namespace ED.Assistant.Plugins.GalaxyPlotter.Routes;

/// <summary>
/// Reads a Galaxy Plotter route from Spansh: its results link
/// (https://spansh.co.uk/exact-plotter/results/{job}) and the reply of the results API.
/// </summary>
public static partial class GalaxyPlotterFormat
{
    public const string Host = "spansh.co.uk";
    public const string ResultsApi = "https://spansh.co.uk/api/results/";

    /// <summary>The Galaxy Plotter's path on spansh.co.uk.</summary>
    public const string PlotterPath = "exact-plotter";

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex JobId();

    /// <summary>
    /// The job of a Galaxy Plotter results page ("https://spansh.co.uk/exact-plotter/results/5B05…"),
    /// of its API link (".../api/results/5B05…"), or a bare job id. Results pages of Spansh's other
    /// plotters are refused: their routes have no refuel stops.
    /// </summary>
    public static bool TryParseLink(string? text, out string job)
    {
        job = string.Empty;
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
        if (results < 1 || results + 1 >= segments.Length || !JobId().IsMatch(segments[results + 1]))
            return false;

        var tool = segments[results - 1];
        if (!tool.Equals(PlotterPath, StringComparison.OrdinalIgnoreCase) && !tool.Equals("api", StringComparison.OrdinalIgnoreCase))
            return false;

        job = segments[results + 1];
        return true;
    }

    /// <summary>
    /// A results reply: <c>{"result":{"jumps":[{"name":…,"must_refuel":…,"has_neutron":…}, …]}}</c>
    /// (or the result itself). Read forward-only from the UTF-8 bytes: only the three fields shown are
    /// looked at, everything else (coordinates, fuel, the search's parameters) is skipped unread.
    /// </summary>
    public static bool TryParseResults(ReadOnlySpan<byte> json, out IReadOnlyList<GalaxyJump> jumps, out string error)
    {
        jumps = [];
        try
        {
            var reader = new Utf8JsonReader(json, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                error = "Spansh's reply isn't a Galaxy Plotter route.";
                return false;
            }

            List<GalaxyJump>? list = null;
            string? spanshError = null;
            ReadRoute(ref reader, ref list, ref spanshError, allowResult: true);

            if (list is null)
            {
                error = spanshError is { Length: > 0 }
                    ? $"Spansh couldn't plot this route: {spanshError}"
                    : "Spansh's reply has no Galaxy Plotter route in it. Paste the link of a Galaxy Plotter results page.";
                return false;
            }

            if (list.Count == 0)
            {
                error = "The Spansh route has no systems.";
                return false;
            }

            jumps = list;
            error = string.Empty;
            return true;
        }
        catch (JsonException)
        {
            error = "Spansh's reply isn't a Galaxy Plotter route.";
            return false;
        }
    }

    /// <summary>The properties of the reply's root (or of its "result"), positioned on its StartObject.</summary>
    private static void ReadRoute(ref Utf8JsonReader reader, ref List<GalaxyJump>? jumps, ref string? error, bool allowResult)
    {
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            if (allowResult && reader.ValueTextEquals("result"u8))
            {
                reader.Read();
                if (reader.TokenType == JsonTokenType.StartObject)
                    ReadRoute(ref reader, ref jumps, ref error, allowResult: false);
                else
                    reader.Skip();
            }
            else if (reader.ValueTextEquals("jumps"u8))
            {
                reader.Read();
                if (reader.TokenType == JsonTokenType.StartArray)
                    jumps = ReadJumps(ref reader);
                else
                    reader.Skip();
            }
            else if (reader.ValueTextEquals("error"u8))
            {
                reader.Read();
                if (reader.TokenType == JsonTokenType.String)
                    error = reader.GetString();
                else
                    reader.Skip();
            }
            else
            {
                reader.Read();
                reader.Skip();
            }
        }
    }

    private static List<GalaxyJump> ReadJumps(ref Utf8JsonReader reader)
    {
        var jumps = new List<GalaxyJump>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                continue;
            }

            string? name = null;
            bool refuel = false, neutron = false;
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (reader.ValueTextEquals("name"u8) || reader.ValueTextEquals("system"u8))
                {
                    reader.Read();
                    if (reader.TokenType == JsonTokenType.String)
                        name = reader.GetString();
                    else
                        reader.Skip();
                }
                else if (reader.ValueTextEquals("must_refuel"u8))
                {
                    reader.Read();
                    refuel = Flag(ref reader);
                }
                else if (reader.ValueTextEquals("has_neutron"u8))
                {
                    reader.Read();
                    neutron = Flag(ref reader);
                }
                else
                {
                    reader.Read();
                    reader.Skip();
                }
            }

            var system = name?.Trim();
            if (!string.IsNullOrEmpty(system))
                jumps.Add(new GalaxyJump(system, refuel, neutron));
        }
        return jumps;
    }

    /// <summary>true, or a non-zero number; anything else (false, null, an object) is no.</summary>
    private static bool Flag(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.True:
                return true;
            case JsonTokenType.Number:
                return reader.TryGetDouble(out var value) && value != 0;
            default:
                reader.Skip();
                return false;
        }
    }
}
