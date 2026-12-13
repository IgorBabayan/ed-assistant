using System.Diagnostics;
using System.Text.Json;
using ED.Assistant.Plugins.TradeRoute.Routes;

namespace ED.Assistant.Plugins.TradeRoute.Services;

/// <summary>Keeps the imported milk run between runs.</summary>
public interface ITradeRouteStore
{
    MilkRun? Load();

    /// <summary>Saved in the background; null removes it.</summary>
    void Save(MilkRun? route);
}

/// <summary>
/// <see cref="ITradeRouteStore"/> in "trade-route.json" in the plugin's data folder. Read once; writes run in
/// the background one after another, and one already superseded is skipped.
/// </summary>
internal sealed class TradeRouteStore : ITradeRouteStore
{
    internal const string FileName = "trade-route.json";

    private sealed record TradeRouteFile(string Name, string Source, DateTime Imported, TradeLoopFile[] Loops);

    private sealed record TradeLoopFile(int Profit, int AverageProfit, double TotalDistance, TradeHop[] Hops);

    private readonly string _path;
    private readonly Lock _lock = new();
    private bool _loaded;
    private MilkRun? _route;
    private Task _saving = Task.CompletedTask;

    public TradeRouteStore(IPluginContext context) : this(Path.Combine(context.DataDirectory, FileName)) { }

    internal TradeRouteStore(string path) => _path = path;

    /// <summary>The pending writes; completes when the last change is on disk.</summary>
    internal Task Saving
    {
        get
        {
            lock (_lock)
                return _saving;
        }
    }

    public MilkRun? Load()
    {
        lock (_lock)
        {
            if (!_loaded)
            {
                _route = Read();
                _loaded = true;
            }
            return _route;
        }
    }

    public void Save(MilkRun? route)
    {
        lock (_lock)
        {
            _loaded = true;
            _route = route;
            _saving = _saving.ContinueWith(_ => Write(route), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private MilkRun? Read()
    {
        try
        {
            if (!File.Exists(_path))
                return null;

            using var stream = File.OpenRead(_path);
            var file = JsonSerializer.Deserialize<TradeRouteFile>(stream);
            var loops = file?.Loops?
                .Where(l => l?.Hops is { Length: > 0 } hops && hops.All(Valid))
                .Select(l => new TradeLoop(l.Profit, l.AverageProfit, l.TotalDistance, l.Hops))
                .ToArray();
            return file is null || loops is not { Length: > 0 }
                ? null
                : new MilkRun(file.Name ?? "Milk run", file.Source ?? string.Empty, file.Imported, loops);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // A broken file only loses the route, it must not break the page
            Trace.WriteLine($"Trade route: cannot read {_path}: {ex.Message}");
            return null;
        }
    }

    private static bool Valid(TradeHop? hop) =>
        hop is { Source.Station: not null, Source.System: not null, Destination.Station: not null, Destination.System: not null, Commodity: not null };

    private void Write(MilkRun? route)
    {
        // Only the newest route needs to reach the disk
        lock (_lock)
        {
            if (!ReferenceEquals(route, _route))
                return;
        }

        try
        {
            if (route is null)
            {
                File.Delete(_path);
                return;
            }

            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var file = new TradeRouteFile(route.Name, route.Source, route.Imported,
                [.. route.Loops.Select(l => new TradeLoopFile(l.Profit, l.AverageProfit, l.TotalDistance, [.. l.Hops]))]);
            // Temp file + swap: a crash mid-write can't leave a broken file
            var tempPath = _path + ".tmp";
            using (var stream = File.Create(tempPath))
                JsonSerializer.Serialize(stream, file);
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Trade route: cannot write {_path}: {ex.Message}");
        }
    }
}
