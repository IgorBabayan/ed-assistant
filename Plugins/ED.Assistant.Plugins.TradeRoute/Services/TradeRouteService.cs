using System.Globalization;
using ED.Assistant.Plugins.TradeRoute.Routes;

namespace ED.Assistant.Plugins.TradeRoute.Services;

/// <summary>What an import did, said to the commander.</summary>
public sealed record TradeImportResult(bool IsSuccess, string Message);

/// <summary>The imported Spansh milk run.</summary>
public interface ITradeRouteService
{
    MilkRun? Current { get; }

    /// <summary>Raised (on any thread) when a milk run is imported or cleared.</summary>
    event EventHandler? Changed;

    /// <summary>A Spansh milk run results link (https://spansh.co.uk/milk-run/results/…).</summary>
    Task<TradeImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default);

    void Clear();
}

/// <summary>
/// Imports a milk run from its results link: one GET of the job's results, asked again every
/// <see cref="PollDelay"/> while Spansh is still working it out (a search just started), up to
/// <see cref="MaxPolls"/> times. The route is immutable and saved in the background.
/// </summary>
internal sealed class TradeRouteService : ITradeRouteService
{
    internal const int MaxPolls = 30;
    internal static readonly TimeSpan PollDelay = TimeSpan.FromSeconds(1);

    private readonly ITradeRouteStore _store;
    private readonly ISpanshResultsClient _spansh;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Lock _lock = new();
    private MilkRun? _current;

    public TradeRouteService(ITradeRouteStore store, ISpanshResultsClient spansh) : this(store, spansh, Task.Delay) { }

    internal TradeRouteService(ITradeRouteStore store, ISpanshResultsClient spansh, Func<TimeSpan, CancellationToken, Task> delay)
    {
        _store = store;
        _spansh = spansh;
        _delay = delay;
        _current = store.Load();
    }

    public MilkRun? Current
    {
        get
        {
            lock (_lock)
                return _current;
        }
    }

    public event EventHandler? Changed;

    public async Task<TradeImportResult> ImportLinkAsync(string link, CancellationToken cancellationToken = default)
    {
        if (!SpanshMilkRunFormat.TryParseLink(link, out var job))
            return new TradeImportResult(false, "Paste the link of a Spansh milk run results page, like https://spansh.co.uk/milk-run/results/…");

        IReadOnlyList<TradeLoop> loops = [];
        try
        {
            for (var poll = 1; ; poll++)
            {
                var reply = await _spansh.GetAsync(job, cancellationToken);
                var parsed = SpanshMilkRunFormat.ParseResults(reply.Json, out loops, out var error);
                if (parsed == MilkRunReply.Error)
                    return new TradeImportResult(false, error);
                if (parsed == MilkRunReply.Loops && !reply.IsPending)
                    break;
                if (poll >= MaxPolls)
                    return new TradeImportResult(false, "Spansh is still working the search out. Try again in a moment.");

                await _delay(PollDelay, cancellationToken);
            }
        }
        catch (SpanshResultsException ex)
        {
            return new TradeImportResult(false, ex.Message);
        }

        if (loops.Count == 0)
            return new TradeImportResult(false, "Spansh found no loops for this search. Widen it on Spansh and copy the new link.");

        var route = new MilkRun($"Milk run · {Plural(loops.Count, "loop")}", link.Trim(), DateTime.UtcNow, loops);
        lock (_lock)
        {
            _current = route;
            _store.Save(route);
        }
        Changed?.Invoke(this, EventArgs.Empty);

        var best = loops.Max(l => l.Profit);
        return new TradeImportResult(true, $"Imported {Plural(loops.Count, "loop")}. The best makes {Count(best)} Cr per tonne a lap.");
    }

    public void Clear()
    {
        lock (_lock)
        {
            if (_current is null)
                return;
            _current = null;
            _store.Save(null);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal static string Count(int count) => count.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>"1 loop", "12 loops".</summary>
    internal static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{Count(count)} {noun}s";
}
