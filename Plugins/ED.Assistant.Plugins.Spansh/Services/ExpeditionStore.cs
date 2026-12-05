using System.Diagnostics;
using System.Text.Json;
using ED.Assistant.Plugins.Spansh.Routes;

namespace ED.Assistant.Plugins.Spansh.Services;

/// <summary>Keeps the imported route and its ticked stops between runs.</summary>
public interface IExpeditionStore
{
    Expedition? Load();

    /// <summary>Saved in the background; null removes it.</summary>
    void Save(Expedition? expedition);
}

/// <summary>
/// <see cref="IExpeditionStore"/> in "expedition.json" in the plugin's data folder (removed with
/// the plugin's data). Read once; writes run in the background one after another, and one
/// already superseded by a newer change is skipped.
/// </summary>
internal sealed class ExpeditionStore : IExpeditionStore
{
    internal const string FileName = "expedition.json";

    // The file's shape: the route type keeps its lookups to itself
    private sealed record ExpeditionFile(string Name, ExpeditionKind Kind, string Source, DateTime Imported,
        ExpeditionStop[] Stops, string[] Visited);

    private readonly string _path;
    private readonly Lock _lock = new();
    private bool _loaded;
    private Expedition? _expedition;
    private Task _saving = Task.CompletedTask;

    public ExpeditionStore(IPluginContext context) : this(Path.Combine(context.DataDirectory, FileName)) { }

    internal ExpeditionStore(string path) => _path = path;

    /// <summary>The pending writes; completes when the last change is on disk.</summary>
    internal Task Saving
    {
        get
        {
            lock (_lock)
                return _saving;
        }
    }

    public Expedition? Load()
    {
        lock (_lock)
        {
            if (!_loaded)
            {
                _expedition = Read();
                _loaded = true;
            }
            return _expedition;
        }
    }

    public void Save(Expedition? expedition)
    {
        lock (_lock)
        {
            _loaded = true;
            _expedition = expedition;
            _saving = _saving.ContinueWith(_ => Write(expedition), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    private Expedition? Read()
    {
        try
        {
            if (!File.Exists(_path))
                return null;

            using var stream = File.OpenRead(_path);
            var file = JsonSerializer.Deserialize<ExpeditionFile>(stream);
            if (file is null || file.Stops is not { Length: > 0 })
                return null;

            var stops = file.Stops
                .Where(s => s is not null && !string.IsNullOrWhiteSpace(s.System))
                .Select(s => s with { Bodies = s.Bodies ?? [] })
                .ToArray();
            return stops.Length == 0
                ? null
                : new Expedition(file.Name ?? "Route", file.Kind, file.Source ?? string.Empty, file.Imported,
                    SpanshFormat.RepairCarrierJumps(file.Kind, stops), file.Visited ?? []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            // A broken file only loses the route, it must not break the page
            Trace.WriteLine($"Spansh: cannot read {_path}: {ex.Message}");
            return null;
        }
    }

    private void Write(Expedition? expedition)
    {
        // Ticking stops saves often: only the newest route needs to reach the disk
        lock (_lock)
        {
            if (!ReferenceEquals(expedition, _expedition))
                return;
        }

        try
        {
            if (expedition is null)
            {
                File.Delete(_path);
                return;
            }

            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var file = new ExpeditionFile(expedition.Name, expedition.Kind, expedition.Source, expedition.Imported,
                [.. expedition.Stops], [.. expedition.Visited]);
            // Temp file + swap: a crash mid-write can't leave a broken file
            var tempPath = _path + ".tmp";
            File.WriteAllText(tempPath, JsonSerializer.Serialize(file));
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Spansh: cannot write {_path}: {ex.Message}");
        }
    }
}
