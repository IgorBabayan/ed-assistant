using System.Diagnostics;
using System.Text.Json;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;

namespace ED.Assistant.Plugins.GalaxyPlotter.Services;

/// <summary>Keeps the imported route and its visited systems between runs.</summary>
public interface IGalaxyRouteStore
{
    GalaxyRoute? Load();

    /// <summary>Saved in the background; null removes it.</summary>
    void Save(GalaxyRoute? route);
}

/// <summary>
/// <see cref="IGalaxyRouteStore"/> in "galaxy-plotter.json" in the plugin's data folder. Read
/// once; writes run in the background one after another, and one already superseded is skipped.
/// </summary>
internal sealed class GalaxyRouteStore : IGalaxyRouteStore
{
    internal const string FileName = "galaxy-plotter.json";

    // The file's shape: the route type keeps its lookups to itself
    private sealed record GalaxyRouteFile(string Name, string Source, DateTime Imported, GalaxyJump[] Jumps, string[]? Visited = null);

    private readonly string _path;
    private readonly Lock _lock = new();
    private bool _loaded;
    private GalaxyRoute? _route;
    private Task _saving = Task.CompletedTask;

    public GalaxyRouteStore(IPluginContext context) : this(Path.Combine(context.DataDirectory, FileName)) { }

    internal GalaxyRouteStore(string path) => _path = path;

    /// <summary>The pending writes; completes when the last change is on disk.</summary>
    internal Task Saving
    {
        get
        {
            lock (_lock)
                return _saving;
        }
    }

    public GalaxyRoute? Load()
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

    public void Save(GalaxyRoute? route)
    {
        lock (_lock)
        {
            _loaded = true;
            _route = route;
            _saving = _saving.ContinueWith(_ => Write(route), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private GalaxyRoute? Read()
    {
        try
        {
            if (!File.Exists(_path))
                return null;

            using var stream = File.OpenRead(_path);
            var file = JsonSerializer.Deserialize<GalaxyRouteFile>(stream);
            var jumps = file?.Jumps?
                .Where(j => j is not null && !string.IsNullOrWhiteSpace(j.System))
                .ToArray();
            return file is null || jumps is not { Length: > 0 }
                ? null
                : new GalaxyRoute(file.Name ?? "Galaxy plotter", file.Source ?? string.Empty, file.Imported, jumps, file.Visited ?? []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // A broken file only loses the route, it must not break the page
            Trace.WriteLine($"Galaxy plotter: cannot read {_path}: {ex.Message}");
            return null;
        }
    }

    private void Write(GalaxyRoute? route)
    {
        // Ticking systems saves often: only the newest route needs to reach the disk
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

            var file = new GalaxyRouteFile(route.Name, route.Source, route.Imported, [.. route.Jumps], [.. route.Visited]);
            // Temp file + swap: a crash mid-write can't leave a broken file
            var tempPath = _path + ".tmp";
            using (var stream = File.Create(tempPath))
                JsonSerializer.Serialize(stream, file);
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Galaxy plotter: cannot write {_path}: {ex.Message}");
        }
    }
}
