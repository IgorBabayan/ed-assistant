using System.Text;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.Explorer;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Services;
using ED.Assistant.Plugins.Explorer.ViewModels;
using Material.Icons;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Tests.Explorer;

/// <summary>The discovery log: stored by the sync service, built once from old journals, shown on its own page.</summary>
public sealed class DiscoveryLogTests : IDisposable
{
    private const string File1 = "Journal.2026-12-04T060000.01.log";
    private const long Sol = 10477373803;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-discoveries-");
    private readonly ExplorerDbFactory _factory;
    private readonly FakeHost _host;

    public DiscoveryLogTests()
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

    private static string Scan(int bodyId, string name) =>
        $$"""{"timestamp":"2026-12-04T06:0{{bodyId}}:00Z","event":"Scan","ScanType":"Detailed","BodyName":"{{name}}","BodyID":{{bodyId}},"StarSystem":"Sol","SystemAddress":{{Sol}},"PlanetClass":"Icy body","TerraformState":"","MassEM":0.1,"WasDiscovered":false,"WasMapped":false,"WasFootfalled":false}""";

    private static string Mapped(int bodyId) =>
        $$"""{"timestamp":"2026-12-04T07:00:00Z","event":"SAAScanComplete","BodyName":"x","SystemAddress":{{Sol}},"BodyID":{{bodyId}},"ProbesUsed":4,"EfficiencyTarget":6}""";

    private const string CodexLine =
        """{"timestamp":"2026-12-04T09:00:00Z","event":"CodexEntry","EntryID":2420407,"Name_Localised":"Stratum Tectonicas - Lime","Category_Localised":"Biological and Geological","SubCategory_Localised":"Organic structures","Region_Localised":"Inner Orion Spur","System":"Sol","SystemAddress":10477373803,"IsNewEntry":true,"VoucherAmount":2500}""";

    private (long Start, long End) Append(params string[] lines)
    {
        var path = Path.Combine(_folder.FullName, File1);
        var start = File.Exists(path) ? new FileInfo(path).Length : 0;
        File.AppendAllText(path, string.Concat(lines.Select(l => l + "\r\n")), new UTF8Encoding(false));
        return (start, new FileInfo(path).Length);
    }

    private async Task<(ExplorerSyncService Sync, List<ExplorerSyncResult> Results)> StartAsync()
    {
        var sync = new ExplorerSyncService(_factory, _host);
        var results = new List<ExplorerSyncResult>();
        sync.Synced += (_, r) => { lock (results) results.Add(r); };
        await sync.StartAsync(CancellationToken.None);
        return (sync, results);
    }

    private (DiscoveryKind Kind, string Name)[] Log()
    {
        using var db = _factory.Create();
        return db.Discoveries.AsNoTracking().OrderBy(d => d.Kind).ThenBy(d => d.Name)
            .Select(d => new { d.Kind, d.Name }).AsEnumerable().Select(d => (d.Kind, d.Name)).ToArray();
    }

    private bool IsBackfilled()
    {
        using var db = _factory.Create();
        return db.Meta.Any(m => m.Key == ExplorerMeta.DiscoveriesBackfilled);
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
    public async Task InitialImport_FillsTheLog_AndMarksItBuilt()
    {
        Append(Scan(1, "Sol 1"), Scan(2, "Sol 2"), Mapped(2), CodexLine);

        var (sync, results) = await StartAsync();
        using var disposeSync = sync;

        Assert.Equal(new[]
        {
            (DiscoveryKind.FirstDiscovery, "Sol 1"),
            (DiscoveryKind.FirstDiscovery, "Sol 2"),
            (DiscoveryKind.FirstMapped, "Sol 2"),
            (DiscoveryKind.Codex, "Stratum Tectonicas - Lime")
        }, Log());
        var result = Assert.Single(results);
        Assert.True(result.IsInitialImport);
        Assert.Equal(4, result.DiscoveriesAdded);
        Assert.True(IsBackfilled());
    }

    [Fact]
    public async Task Restart_ReadsNothingTwice()
    {
        Append(Scan(1, "Sol 1"), CodexLine);
        using ((await StartAsync()).Sync) { }

        var (sync, results) = await StartAsync();
        using var disposeSync = sync;

        Assert.Equal(2, Log().Length);
        Assert.Empty(results);   // nothing changed: no Synced
    }

    [Fact]
    public async Task DatabaseOlderThanTheLog_IsBackfilledOnce_FromEveryJournal()
    {
        Append(Scan(1, "Sol 1"), Scan(2, "Sol 2"), Mapped(2));
        using ((await StartAsync()).Sync) { }

        // As it was before the log existed: bodies and cursor, no discoveries, no marker
        using (var db = _factory.Create())
        {
            db.Discoveries.RemoveRange(db.Discoveries);
            db.Meta.RemoveRange(db.Meta);
            db.SaveChanges();
        }

        var (sync, results) = await StartAsync();
        using (sync)
        {
            Assert.Equal(3, Log().Length);
            Assert.True(IsBackfilled());
            var result = Assert.Single(results);
            Assert.False(result.IsInitialImport);
            Assert.Equal(3, result.DiscoveriesAdded);
            Assert.True(result.HasChanges);
        }

        // Next start: the marker is there, the journals aren't read again
        using (var db = _factory.Create())
        {
            db.Discoveries.RemoveRange(db.Discoveries);
            db.SaveChanges();
        }

        using ((await StartAsync()).Sync)
            Assert.Empty(Log());
    }

    [Fact]
    public async Task LiveBatch_AddsToTheLog_AndSkipsWhatIsThere()
    {
        Append(Scan(1, "Sol 1"));
        var (sync, results) = await StartAsync();
        using var disposeSync = sync;

        var (start, end) = Append(Scan(2, "Sol 2"), Scan(1, "Sol 1"));
        _host.Lines(new PluginJournalBatch(File1, start, end,
            [new PluginJournalEntry("Scan", Scan(2, "Sol 2")), new PluginJournalEntry("Scan", Scan(1, "Sol 1"))]));
        _host.Changed();

        await WaitUntil(() => { lock (results) return results.Any(r => !r.IsInitialImport && r.DiscoveriesAdded == 1); });
        Assert.Equal(new[] { (DiscoveryKind.FirstDiscovery, "Sol 1"), (DiscoveryKind.FirstDiscovery, "Sol 2") }, Log());
        lock (results)
            Assert.All(results, r => Assert.True(r.IsSuccess));
    }

    [Fact]
    public void SyncResult_DiscoveriesCountAsChanges()
    {
        Assert.False(new ExplorerSyncResult(false, null, 0, 0, 0, null).HasChanges);
        Assert.True(new ExplorerSyncResult(false, null, 0, 0, 0, null, DiscoveriesAdded: 1).HasChanges);
        Assert.True(new ExplorerSyncResult(false, null, 0, 0, 1, null).HasChanges);
    }

    private void Seed()
    {
        using var db = _factory.Create();
        db.Database.Migrate();
        db.Discoveries.AddRange(
            Entry(1, DiscoveryKind.FirstDiscovery, "Byeia Aod 3", "Earthlike body", "Byeia Aod", day: 1),
            Entry(2, DiscoveryKind.FirstMapped, "Byeia Aod 3", "Earthlike body", "Byeia Aod", day: 2),
            Entry(3, DiscoveryKind.FirstFootfall, "Col 285 4 a", "Rocky body", "Col 285", day: 3),
            Entry(4, DiscoveryKind.Codex, "Stratum Tectonicas - Lime", "Biological · Stratum", "Col 285", day: 4, region: "Inner Orion Spur", value: 2500),
            Entry(5, DiscoveryKind.FirstDiscovery, "100% Pure_Star", "Class K star", "Odd", day: 5));
        db.SaveChanges();
    }

    private static ExplorerDiscovery Entry(int id, DiscoveryKind kind, string name, string detail, string system, int day,
        string region = "", long value = 0) => new()
    {
        Id = id,
        Kind = kind,
        Key = $"k{id}",
        SystemAddress = id,
        StarSystem = system,
        Name = name,
        Detail = detail,
        Region = region,
        Date = new DateTime(2026, 12, day, 12, 0, 0, DateTimeKind.Utc),
        Value = value
    };

    private string[] Query(DiscoveryKind? kind, string? search)
    {
        Seed();
        using var db = _factory.Create();
        return DiscoveryQuery.Newest(DiscoveryQuery.Filter(db.Discoveries.AsNoTracking(), kind, search))
            .Select(d => d.Key).ToArray();
    }

    [Fact]
    public void Query_NewestFirst() =>
        Assert.Equal(new[] { "k5", "k4", "k3", "k2", "k1" }, Query(null, null));

    [Theory]
    [InlineData(DiscoveryKind.FirstDiscovery, null, new[] { "k5", "k1" })]
    [InlineData(DiscoveryKind.Codex, null, new[] { "k4" })]
    [InlineData(null, "byeia", new[] { "k2", "k1" })]          // name, case-insensitive
    [InlineData(null, "col 285", new[] { "k4", "k3" })]        // system
    [InlineData(null, "earthlike", new[] { "k2", "k1" })]      // type
    [InlineData(null, "orion", new[] { "k4" })]                // region
    [InlineData(DiscoveryKind.FirstMapped, "byeia", new[] { "k2" })]
    [InlineData(null, "100%", new[] { "k5" })]                 // % is literal
    [InlineData(null, "_", new[] { "k5" })]                    // _ is literal
    public void Query_FiltersByKindAndSearch(DiscoveryKind? kind, string? search, string[] expected) =>
        Assert.Equal(expected, Query(kind, search));

    [Fact]
    public void Row_ShowsSystemAndRegion_AndOnlyCodexVouchers()
    {
        var codex = DiscoveryItemViewModel.From(Entry(4, DiscoveryKind.Codex, "Stratum", "Biological · Stratum", "Col 285", 4, "Inner Orion Spur", 2500));
        Assert.Equal("Col 285 · Inner Orion Spur", codex.Where);
        Assert.Equal("2,500", codex.Value);
        Assert.Equal("Codex entries", codex.KindText);
        Assert.Equal(MaterialIconKind.BookOpenVariant, codex.Icon);
        Assert.True(codex.IsCodex);

        var body = DiscoveryItemViewModel.From(Entry(3, DiscoveryKind.FirstFootfall, "Col 285 4 a", "Rocky body", "Col 285", 3));
        Assert.Equal("Col 285", body.Where);
        Assert.Equal(string.Empty, body.Value);
        Assert.Equal("First footfall", body.KindText);
        Assert.Equal(MaterialIconKind.ShoePrint, body.Icon);
        Assert.False(body.IsCodex);
    }

    [Fact]
    public void Plugin_HasExplorerAndDiscoveriesPages()
    {
        var pages = new ExplorerPlugin().GetPages().ToArray();

        Assert.Equal(new[] { "Explorer", "Discoveries" }, pages.Select(p => p.Title));
        Assert.Equal(typeof(DiscoveriesViewModel), pages[1].ViewModelType);
        Assert.Equal(MaterialIconKind.CompassRose, pages[1].Icon);
    }
}
