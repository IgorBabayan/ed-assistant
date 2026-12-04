using System.Globalization;
using System.Text;
using ED.Assistant.Plugins.Spansh.Routes;

namespace ED.Assistant.Plugins.Spansh.ViewModels;

/// <summary>Ready-to-bind texts of the imported route, for the Expedition page header and the overlay.</summary>
public sealed record ExpeditionDisplay
{
    public static ExpeditionDisplay Hidden { get; } = new();

    public bool IsVisible { get; init; }
    public bool IsComplete { get; init; }

    /// <summary>"Road to Riches · 40 systems".</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>"Road to Riches".</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>"12 / 40 systems · 18.4 M of 120 M".</summary>
    public string Progress { get; init; } = string.Empty;

    /// <summary>The next stop, ready to paste into the galaxy map; empty when the route is done.</summary>
    public string NextSystem { get; init; } = string.Empty;

    /// <summary>"3 jumps · 2 bodies · 1.2 M", or "Route complete".</summary>
    public string NextDetail { get; init; } = string.Empty;

    public static ExpeditionDisplay From(Expedition? expedition)
    {
        if (expedition is null)
            return Hidden;

        var visited = expedition.VisitedCount;
        var total = expedition.Stops.Count;
        var value = expedition.Value;
        var progress = Count(visited) + " / " + Count(total) + " systems";
        if (value > 0)
            progress += " · " + Credits(expedition.VisitedValue) + " of " + Credits(value);

        var next = expedition.Next;
        return new ExpeditionDisplay
        {
            IsVisible = true,
            IsComplete = next is null,
            Title = expedition.Name,
            Kind = Expedition.KindName(expedition.Kind),
            Progress = progress,
            NextSystem = next?.System ?? string.Empty,
            NextDetail = next is null ? "Route complete" : StopSummary(next)
        };
    }

    /// <summary>"3 jumps · 2 bodies · 1.2 M": what one stop is worth.</summary>
    public static string StopSummary(ExpeditionStop stop)
    {
        var text = new StringBuilder(Jumps(stop.Jumps));
        if (stop.Bodies.Count > 0)
            text.Append(" · ").Append(stop.Bodies.Count == 1 ? "1 body" : Count(stop.Bodies.Count) + " bodies");
        if (stop.Value > 0)
            text.Append(" · ").Append(Credits(stop.Value));
        return text.ToString();
    }

    /// <summary>"1 · Earth-like world, A 2 · Stratum Tectonicas": the bodies, named without their system.</summary>
    public static string Bodies(ExpeditionStop stop)
    {
        if (stop.Bodies.Count == 0)
            return string.Empty;

        var text = new StringBuilder();
        foreach (var body in stop.Bodies)
        {
            if (text.Length > 0)
                text.Append(", ");
            text.Append(ShortName(stop.System, body.Name))
                .Append(" · ")
                .Append(body.Species.Length > 0 ? body.Species : body.Subtype);
        }
        return text.ToString();
    }

    /// <summary>"Sol 3" in Sol is "3"; a body named on its own keeps its name.</summary>
    internal static string ShortName(string system, string body) =>
        body.Length > system.Length + 1 && body.StartsWith(system, StringComparison.OrdinalIgnoreCase) && body[system.Length] == ' '
            ? body[(system.Length + 1)..]
            : body;

    public static string Jumps(int jumps) => jumps == 1 ? "1 jump" : Count(jumps) + " jumps";

    /// <summary>"18.4 M", "1.2 B".</summary>
    public static string Credits(long credits)
    {
        var millions = Math.Round(credits / 1_000_000m, 2);
        return millions >= 1000m
            ? (millions / 1000m).ToString("0.##", CultureInfo.InvariantCulture) + " B"
            : millions.ToString("0.##", CultureInfo.InvariantCulture) + " M";
    }

    private static string Count(int count) => count.ToString("#,0", CultureInfo.InvariantCulture);
}
