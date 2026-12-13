using System.Text.Json;
using System.Text.RegularExpressions;

namespace ED.Assistant.Plugins.TradeRoute.Routes;

/// <summary>What a results reply holds.</summary>
public enum MilkRunReply
{
    /// <summary>The loops are there.</summary>
    Loops,

    /// <summary>Spansh is still working the search out: ask again in a moment.</summary>
    Pending,

    /// <summary>The search failed, or the reply isn't a milk run.</summary>
    Error
}

/// <summary>
/// Reads a Spansh milk run: its results link
/// (https://spansh.co.uk/milk-run/results/{job}?loop_size=2&amp;…) and the reply of
/// https://spansh.co.uk/api/results/{job}.
/// </summary>
public static partial class SpanshMilkRunFormat
{
    public const string Host = "spansh.co.uk";
    public const string ResultsApi = "https://spansh.co.uk/api/results/";

    [GeneratedRegex("^[A-Fa-f0-9]{8}-[A-Fa-f0-9]{4}-[A-Fa-f0-9]{4}-[A-Fa-f0-9]{4}-[A-Fa-f0-9]{12}$")]
    private static partial Regex Job();

    /// <summary>
    /// The job of a milk run results page ("https://www.spansh.co.uk/milk-run/results/175ED2D2-…?loop_size=2…"),
    /// of its API ("https://spansh.co.uk/api/results/175ED2D2-…"), or a bare job id. The query is ignored:
    /// the job holds the search.
    /// </summary>
    public static bool TryParseLink(string? text, out string job)
    {
        job = string.Empty;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
            return false;

        if (Job().IsMatch(text))
        {
            job = text.ToUpperInvariant();
            return true;
        }

        if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var uri) ||
            !(uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + Host, StringComparison.OrdinalIgnoreCase)))
            return false;

        // /milk-run/results/{job}, or the API's /api/results/{job}
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var results = Array.FindIndex(segments, s => s.Equals("results", StringComparison.OrdinalIgnoreCase));
        if (results < 1 || results + 1 >= segments.Length || !Job().IsMatch(segments[results + 1]))
            return false;

        var kind = segments[results - 1];
        if (!kind.Equals("milk-run", StringComparison.OrdinalIgnoreCase) && !kind.Equals("api", StringComparison.OrdinalIgnoreCase))
            return false;

        job = segments[results + 1].ToUpperInvariant();
        return true;
    }

    /// <summary>The results API address of <paramref name="job"/>.</summary>
    public static string ResultsUrl(string job) => ResultsApi + Uri.EscapeDataString(job);

    /// <summary>
    /// A results reply: its loops in Spansh's order, whether Spansh is still working, or what went wrong.
    /// Loops without a hop are dropped.
    /// </summary>
    public static MilkRunReply ParseResults(ReadOnlyMemory<byte> json, out IReadOnlyList<TradeLoop> loops, out string error)
    {
        loops = [];
        error = string.Empty;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Fail("Spansh's answer isn't a milk run.", out error);

            if (root.TryGetProperty("error", out var failure) && failure.ValueKind == JsonValueKind.String && failure.GetString() is { Length: > 0 } message)
                return Fail($"Spansh couldn't run the search: {message}", out error);
            if (String(root, "status") is "error" or "failed")
                return Fail("Spansh couldn't run the search. Run it again on spansh.co.uk and copy the new link.", out error);

            if (!root.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object)
            {
                // Queued or started: the result comes once the job completes
                if (String(root, "state") is "queued" or "started" or "running" || String(root, "status") is "queued" or "started" or "running")
                    return MilkRunReply.Pending;
                return Fail("Spansh's answer isn't a milk run.", out error);
            }

            if (!result.TryGetProperty("loops", out var items) || items.ValueKind != JsonValueKind.Array)
                return Fail("This link isn't a milk run. Copy the link of a Spansh milk run results page.", out error);

            var list = new List<TradeLoop>(items.GetArrayLength());
            foreach (var item in items.EnumerateArray())
                if (ReadLoop(item) is { } loop)
                    list.Add(loop);

            loops = list;
            return MilkRunReply.Loops;
        }
        catch (JsonException)
        {
            return Fail("Spansh's answer can't be read. Try again in a moment.", out error);
        }
    }

    private static MilkRunReply Fail(string message, out string error)
    {
        error = message;
        return MilkRunReply.Error;
    }

    private static TradeLoop? ReadLoop(JsonElement loop)
    {
        if (loop.ValueKind != JsonValueKind.Object || !loop.TryGetProperty("hops", out var items) || items.ValueKind != JsonValueKind.Array)
            return null;

        var hops = new List<TradeHop>(items.GetArrayLength());
        foreach (var item in items.EnumerateArray())
            if (ReadHop(item) is { } hop)
                hops.Add(hop);
        if (hops.Count == 0)
            return null;

        // Spansh gives the totals; work them out when it doesn't
        var profit = Int(loop, "profit") ?? hops.Sum(h => h.Profit);
        var average = Int(loop, "average_profit") ?? profit / hops.Count;
        var distance = Double(loop, "total_distance") ?? hops.Sum(h => h.Distance);
        return new TradeLoop(profit, average, distance, hops.ToArray());
    }

    private static TradeHop? ReadHop(JsonElement hop)
    {
        if (hop.ValueKind != JsonValueKind.Object
            || Market(hop, "source") is not { } source
            || Market(hop, "destination") is not { } destination
            || !hop.TryGetProperty("commodity", out var commodity) || commodity.ValueKind != JsonValueKind.Object
            || String(commodity, "name") is not { Length: > 0 } name)
            return null;

        var bought = Object(commodity, "source_commodity");
        var sold = Object(commodity, "destination_commodity");
        var buy = bought is { } b ? Int(b, "buy_price") ?? 0 : 0;
        var sell = sold is { } s ? Int(s, "sell_price") ?? 0 : 0;
        return new TradeHop(source, destination, name,
            Double(hop, "distance") ?? 0,
            buy, sell,
            Int(commodity, "profit") ?? Int(hop, "profit") ?? sell - buy,
            bought is { } supply ? Int(supply, "supply") ?? 0 : 0,
            sold is { } demand ? Int(demand, "demand") ?? 0 : 0);
    }

    private static TradeMarket? Market(JsonElement hop, string name)
    {
        if (Object(hop, name) is not { } market
            || String(market, "station") is not { Length: > 0 } station
            || String(market, "system") is not { Length: > 0 } system)
            return null;

        var updated = Long(market, "market_updated_at") is { } seconds and > 0
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : (DateTimeOffset?)null;
        return new TradeMarket(station, system, Long(market, "market_id") ?? 0, Double(market, "distance_to_arrival") ?? 0, updated);
    }

    private static JsonElement? Object(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static string? String(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Double(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : null;

    private static long? Long(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number)
            return null;
        if (value.TryGetInt64(out var whole))
            return whole;
        return value.TryGetDouble(out var number) ? (long)Math.Round(number) : null;
    }

    private static int? Int(JsonElement parent, string name) =>
        Long(parent, name) is { } value ? (int)Math.Clamp(value, int.MinValue, int.MaxValue) : null;
}
