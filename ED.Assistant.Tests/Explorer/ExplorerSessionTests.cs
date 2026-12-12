using System.Text;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Journal;
using ED.Assistant.Plugins.Explorer.Services;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Tests.Explorer;

/// <summary>
/// The session behind the Explorer page's "NEW" marks: the latest LoadGame, read from the journals and
/// kept in ExplorerMeta so it survives an app restart.
/// </summary>
public sealed class ExplorerSessionTests : IDisposable
{
    private const string File1 = "Journal.2026-12-12T084041.01.log";

    private static readonly DateTime FirstLoad = new(2026, 12, 12, 6, 40, 41, DateTimeKind.Utc);
    private static readonly DateTime SecondLoad = new(2026, 12, 12, 9, 0, 0, DateTimeKind.Utc);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-explorer-session-");
    private readonly ExplorerDbFactory _factory;
    private readonly FakeHost _host;

    public ExplorerSessionTests()
    {
        _factory = new ExplorerDbFactory(Path.Combine(_folder.FullName, "explorer.db"));
        _host = new FakeHost(_folder.FullName);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _folder.Delete(recursive: true);
    }

    private sealed class FakeHost(string folder) : IPluginHost
    {
        public event EventHandler? JournalChanged;
        public event EventHandler<PluginJournalBatch>? JournalLinesRead;

        public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult(folder);

        public void Changed() => JournalChanged?.Invoke(this, EventArgs.Empty);
        public void Lines(PluginJournalBatch batch) => JournalLinesRead?.Invoke(this, batch);
    }

    private static string LoadGame(DateTime utc) =>
        $$"""{"timestamp":"{{utc:yyyy-MM-ddTHH:mm:ssZ}}","event":"LoadGame","Commander":"LORD.KORVIN","Ship":"Krait_Light","GameMode":"Solo"}""";

    private static string Scan(DateTime utc, int bodyId) =>
        $$"""{"timestamp":"{{utc:yyyy-MM-ddTHH:mm:ssZ}}","event":"Scan","ScanType":"Detailed","BodyName":"Sol {{bodyId}}","BodyID":{{bodyId}},"StarSystem":"Sol","SystemAddress":10477373803,"PlanetClass":"Water world","TerraformState":"","MassEM":0.5,"WasDiscovered":false,"WasMapped":false}""";

    private (long Start, long End) Append(string file, params string[] lines)
    {
        var path = Path.Combine(_folder.FullName, file);
        var start = File.Exists(path) ? new FileInfo(path).Length : 0;
        File.AppendAllText(path, string.Concat(lines.Select(l => l + "\r\n")), new UTF8Encoding(false));
        return (start, new FileInfo(path).Length);
    }

    private DateTime? StoredSessionStart()
    {
        using var db = _factory.Create();
        return ExplorerMeta.ParseDate(db.Meta.AsNoTracking()
            .Where(m => m.Key == ExplorerMeta.SessionStart)
            .Select(m => m.Value)
            .FirstOrDefault());
    }

    private async Task<(ExplorerSyncService Sync, List<ExplorerSyncResult> Results)> StartAsync()
    {
        var sync = new ExplorerSyncService(_factory, _host);
        var results = new List<ExplorerSyncResult>();
        sync.Synced += (_, r) => { lock (results) results.Add(r); };
        await sync.StartAsync(CancellationToken.None);
        return (sync, results);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the Explorer sync");
            await Task.Delay(20);
        }
    }

    [Fact]
    public void Processor_LoadGame_StartsTheSession()
    {
        var processor = new ExplorerJournalProcessor([]);
        Assert.Null(processor.SessionStart);

        processor.Apply(LoadGame(FirstLoad));

        Assert.Equal(FirstLoad, processor.SessionStart);
        Assert.True(processor.IsSessionStartChanged);

        processor.AcceptChanges();
        Assert.False(processor.IsSessionStartChanged);
    }

    [Fact]
    public void Processor_LoadGame_FromTheHostsLiveBatch_StartsTheSession()
    {
        var processor = new ExplorerJournalProcessor([]);

        processor.Apply("LoadGame", LoadGame(FirstLoad));

        Assert.Equal(FirstLoad, processor.SessionStart);
    }

    [Fact]
    public void Processor_OlderOrSameLoadGame_NeverMovesTheSessionBack()
    {
        var processor = new ExplorerJournalProcessor([], SecondLoad);

        processor.Apply(LoadGame(FirstLoad));
        processor.Apply(LoadGame(SecondLoad));

        Assert.Equal(SecondLoad, processor.SessionStart);
        Assert.False(processor.IsSessionStartChanged);
    }

    [Fact]
    public void FindSessionStart_IsTheLatestLoadGame()
    {
        var lines = new[] { LoadGame(FirstLoad), Scan(FirstLoad.AddMinutes(5), 1), LoadGame(SecondLoad), Scan(SecondLoad.AddMinutes(5), 2) };

        Assert.Equal(SecondLoad, ExplorerJournalProcessor.FindSessionStart(lines));
        Assert.Null(ExplorerJournalProcessor.FindSessionStart([Scan(FirstLoad, 1)]));
    }

    [Fact]
    public void Meta_Date_RoundTrips()
    {
        Assert.Equal(FirstLoad, ExplorerMeta.ParseDate(ExplorerMeta.Format(FirstLoad)));
        Assert.Equal(DateTimeKind.Utc, ExplorerMeta.ParseDate(ExplorerMeta.Format(FirstLoad))!.Value.Kind);
        Assert.Null(ExplorerMeta.ParseDate(null));
        Assert.Null(ExplorerMeta.ParseDate("not a date"));
    }

    [Fact]
    public async Task Import_StoresTheLatestLoadGame()
    {
        Append(File1, LoadGame(FirstLoad), Scan(FirstLoad.AddMinutes(1), 1), LoadGame(SecondLoad), Scan(SecondLoad.AddMinutes(1), 2));

        var (sync, _) = await StartAsync();
        using var disposeSync = sync;

        Assert.Equal(SecondLoad, StoredSessionStart());
    }

    [Fact]
    public async Task LiveLoadGame_UpdatesTheSession_AndTellsThePage()
    {
        Append(File1, LoadGame(FirstLoad), Scan(FirstLoad.AddMinutes(1), 1));
        var (sync, results) = await StartAsync();
        using var disposeSync = sync;
        Assert.Equal(FirstLoad, StoredSessionStart());

        var (start, end) = Append(File1, LoadGame(SecondLoad));
        _host.Lines(new PluginJournalBatch(File1, start, end, [new PluginJournalEntry("LoadGame", LoadGame(SecondLoad))]));
        _host.Changed();

        // No body changed, yet the page hears of it: last session's marks must go
        await WaitUntil(() => { lock (results) return results.Any(r => r.SessionStarted && r.HasChanges); });
        Assert.Equal(SecondLoad, StoredSessionStart());
    }

    [Fact]
    public async Task DatabaseWithoutASession_FindsItInTheCursorsJournal()
    {
        // Read by a version that didn't keep the session: cursor saved, no SessionStart row
        Append(File1, LoadGame(FirstLoad), Scan(FirstLoad.AddMinutes(1), 1));
        var (first, _) = await StartAsync();
        first.Dispose();
        await using (var db = _factory.Create())
        {
            await db.Meta.Where(m => m.Key == ExplorerMeta.SessionStart).ExecuteDeleteAsync();
        }
        Assert.Null(StoredSessionStart());

        // Restarted: the LoadGame is before the cursor, so only the fallback can find it
        var (sync, _) = await StartAsync();
        using var disposeSync = sync;
        Append(File1, Scan(FirstLoad.AddMinutes(2), 2));
        _host.Changed();

        await WaitUntil(() => StoredSessionStart() is not null);
        Assert.Equal(FirstLoad, StoredSessionStart());
    }
}
