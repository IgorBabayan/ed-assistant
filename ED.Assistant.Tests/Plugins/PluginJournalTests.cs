using ED.Assistant.Application.Path;
using ED.Assistant.Application.Plugins;
using ED.Assistant.Application.Settings;
using ED.Assistant.Application.State;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;

namespace ED.Assistant.Tests.Plugins;

/// <summary>Live journal lines for plugins: event names read once by the host, typed on demand.</summary>
public sealed class PluginJournalTests
{
    private const string Jump = """{"timestamp":"2026-12-04T06:00:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"JumpDist":8.5}""";
    private const string Scan = """{"timestamp":"2026-12-04T06:01:00Z","event":"Scan","BodyName":"Sol 3","BodyID":3}""";
    private const string Music = """{"timestamp":"2026-12-04T06:02:00Z","event":"Music","MusicTrack":"Exploration"}""";

    // The plugin's own shape of an event: only the properties it needs
    private sealed record FsdJump(string StarSystem, long SystemAddress, double JumpDist);

    private sealed class Settings : ISettingsStorage
    {
        public event Action<AppSettings>? SettingsSaved { add { } remove { } }
        public Task SaveAsync(string filePath, AppSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AppSettings> LoadAsync(string filePath, CancellationToken cancellationToken = default) => Task.FromResult(new AppSettings());
        public AppSettings Load(string filePath) => new();
    }

    private sealed class Paths : IPathFinder
    {
        public string GetPathToLogs() => "logs";
        public string GetConfigPath() => "config.json";
    }

    private static PluginHost CreateHost() => new(new Settings(), new Paths(), new JournalStateStore());

    [Fact]
    public void Entry_ReadsTheEventIntoThePluginsOwnType()
    {
        var entry = new PluginJournalEntry("FSDJump", Jump);

        Assert.True(entry.Is("FSDJump"));
        Assert.False(entry.Is("fsdjump"));
        Assert.Equal(new FsdJump("Sol", 10477373803, 8.5), entry.Deserialize<FsdJump>());
    }

    [Fact]
    public void Entry_InvalidJson_IsDefault()
        => Assert.Null(new PluginJournalEntry("Scan", "{ broken").Deserialize<FsdJump>());

    [Fact]
    public void Host_NamesEveryLineOnce_AndSkipsLinesWithoutAnEvent()
    {
        using var host = CreateHost();
        var batches = new List<PluginJournalBatch>();
        Assert.False(host.HasLineSubscribers);
        host.JournalLinesRead += (_, batch) => batches.Add(batch);
        Assert.True(host.HasLineSubscribers);

        host.PublishLines("Journal.2026-12-04T060000.01.log", 100, 420, [Jump, "not json", Scan, Music]);

        var batch = Assert.Single(batches);
        Assert.Equal(("Journal.2026-12-04T060000.01.log", 100L, 420L), (batch.FileName, batch.StartPosition, batch.EndPosition));
        Assert.Equal(new[] { "FSDJump", "Scan", "Music" }, batch.Entries.Select(e => e.Event));
        Assert.Equal(Scan, batch.Entries[1].Line);
    }

    [Fact]
    public void Host_WithoutLinesOrListeners_BuildsNoBatch()
    {
        using var host = CreateHost();
        host.PublishLines("Journal.log", 0, 10, [Jump]);   // nobody listens

        var batches = 0;
        host.JournalLinesRead += (_, _) => batches++;
        host.PublishLines("Journal.log", 10, 10, []);

        Assert.Equal(0, batches);
    }

    [Fact]
    public void Host_AFailingPlugin_DoesNotStopTheOthers()
    {
        using var host = CreateHost();
        var seen = 0;
        host.JournalLinesRead += (_, _) => throw new InvalidOperationException("plugin bug");
        host.JournalLinesRead += (_, _) => seen++;

        host.PublishLines("Journal.log", 0, 10, [Jump]);

        Assert.Equal(1, seen);
    }

    [Fact]
    public void OnJournalEvent_ParsesOnlyTheNamedEvent_UntilDisposed()
    {
        using var host = CreateHost();
        var jumps = new List<FsdJump>();

        var subscription = host.OnJournalEvent<FsdJump>("FSDJump", jumps.Add);
        host.PublishLines("Journal.log", 0, 300, [Scan, Jump, Music]);

        subscription.Dispose();
        subscription.Dispose();
        host.PublishLines("Journal.log", 300, 400, [Jump]);

        Assert.Equal("Sol", Assert.Single(jumps).StarSystem);
        Assert.False(host.HasLineSubscribers);
    }

    [Fact]
    public void OnJournalEvent_SkipsLinesThatDontFitTheType()
    {
        using var host = CreateHost();
        var jumps = new List<FsdJump>();
        using var subscription = host.OnJournalEvent<FsdJump>("FSDJump", jumps.Add);

        host.PublishLines("Journal.log", 0, 100, ["""{"event":"FSDJump","JumpDist":"far"}""", Jump]);

        Assert.Single(jumps);
    }

    [Fact]
    public void OnJournalEvent_ChecksItsArguments()
    {
        using var host = CreateHost();

        Assert.Throws<ArgumentNullException>(() => ((IPluginHost)null!).OnJournalEvent<FsdJump>("FSDJump", _ => { }));
        Assert.Throws<ArgumentException>(() => host.OnJournalEvent<FsdJump>("", _ => { }));
        Assert.Throws<ArgumentNullException>(() => host.OnJournalEvent<FsdJump>("FSDJump", null!));
    }
}
