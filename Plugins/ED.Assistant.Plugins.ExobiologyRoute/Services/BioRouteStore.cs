using System.Diagnostics;
using System.Text.Json;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;

namespace ED.Assistant.Plugins.ExobiologyRoute.Services;

/// <summary>Keeps the imported route and its visited planets between runs.</summary>
public interface IBioRouteStore
{
    BioRoute? Load();

    /// <summary>Saved in the background; null removes it.</summary>
    void Save(BioRoute? route);
}

/// <summary>
/// <see cref="IBioRouteStore"/> in "exobiology-route.json" in the plugin's data folder. Read
/// once; writes run in the background one after another, and one already superseded is skipped.
/// </summary>
internal sealed class BioRouteStore : IBioRouteStore
{
    internal const string FileName = "exobiology-route.json";

    // Visited is missing in files written by 1.0.0: those routes start with nothing visited
    private sealed record BioRouteFile(string Name, string Source, DateTime Imported, bool KnowsCollected, BioPlanet[] Planets,
        string[]? Visited = null);

    private readonly string _path;
    private readonly Lock _lock = new();
    private bool _loaded;
    private BioRoute? _route;
    private Task _saving = Task.CompletedTask;

    public BioRouteStore(IPluginContext context) : this(Path.Combine(context.DataDirectory, FileName)) { }

    internal BioRouteStore(string path) => _path = path;

    /// <summary>The pending writes; completes when the last change is on disk.</summary>
    internal Task Saving
    {
        get
        {
            lock (_lock)
                return _saving;
        }
    }

    public BioRoute? Load()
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

    public void Save(BioRoute? route)
    {
        lock (_lock)
        {
            _loaded = true;
            _route = route;
            _saving = _saving.ContinueWith(_ => Write(route), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private BioRoute? Read()
    {
        try
        {
            if (!File.Exists(_path))
                return null;

            using var stream = File.OpenRead(_path);
            var file = JsonSerializer.Deserialize<BioRouteFile>(stream);
            var planets = file?.Planets?
                .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.System) && !string.IsNullOrWhiteSpace(p.Body))
                .ToArray();
            return file is null || planets is not { Length: > 0 }
                ? null
                : new BioRoute(file.Name ?? "Exobiology route", file.Source ?? string.Empty, file.Imported, planets, file.KnowsCollected,
                    file.Visited ?? []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // A broken file only loses the route, it must not break the page
            Trace.WriteLine($"Exobiology route: cannot read {_path}: {ex.Message}");
            return null;
        }
    }

    private void Write(BioRoute? route)
    {
        // Marking planets saves often: only the newest route needs to reach the disk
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

            var file = new BioRouteFile(route.Name, route.Source, route.Imported, route.KnowsCollected, [.. route.Planets], [.. route.Visited]);
            // Temp file + swap: a crash mid-write can't leave a broken file
            var tempPath = _path + ".tmp";
            using (var stream = File.Create(tempPath))
                JsonSerializer.Serialize(stream, file);
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Exobiology route: cannot write {_path}: {ex.Message}");
        }
    }
}
