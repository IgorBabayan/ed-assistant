using ED.Assistant.Domain.Exploration;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Journal;
using ED.Assistant.Plugins.Explorer.Services;
using ED.Assistant.Plugins.Explorer.Valuation;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Tests.Explorer;

/// <summary>Explorer's "Valuable Planets" group lists exactly the planets the "Valuable planet" voice announcement is made for.</summary>
public sealed class ValuablePlanetTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-explorer-valuable-");
    private readonly ExplorerDbFactory _factory;

    public ValuablePlanetTests() =>
        _factory = new ExplorerDbFactory(Path.Combine(_folder.FullName, "explorer.db"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _folder.Delete(recursive: true);
    }

    private static readonly string[] Classes =
    [
        "Earthlike body", "Water world", "Ammonia world", "High metal content body", "Metal rich body", "Rocky body",
        "Rocky ice body", "Icy body", "Sudarsky class I gas giant", "Sudarsky class II gas giant",
        "Sudarsky class III gas giant", "Sudarsky class IV gas giant", "Sudarsky class V gas giant",
        "Gas giant with ammonia based life", "Gas giant with water based life", "Helium rich gas giant", "Water giant",
        "earthlike BODY", " Water world "
    ];

    private static readonly double[] Masses = [0, 0.003, 0.05, 0.3, 0.5, 1, 2.5, 7, 20, 69.5, 476, 1148, 2615, 5000];

    // The host's rule, as JournalStateApplier.ValuableBody applies it to a Scan event
    private static bool Announced(string planetClass, bool terraformable, double mass, bool firstDiscoverer, bool firstMapped) =>
        BodyValues.IsNotableKind(planetClass, terraformable) ||
        BodyValues.Planet(planetClass, terraformable, mass, firstDiscoverer, mapped: true, firstMapped) >= BodyValues.NotableValue;

    [Fact]
    public void Rule_MatchesTheVoiceAnnouncement()
    {
        Assert.Equal(BodyValues.NotableValue, ValuablePlanet.NotableValue);

        foreach (var planetClass in Classes)
        foreach (var terraformable in new[] { false, true })
        foreach (var mass in Masses)
        foreach (var (first, firstMapped) in new[] { (true, true), (false, true), (false, false), (true, false) })
        {
            Assert.Equal(
                BodyValues.Planet(planetClass, terraformable, mass, first, mapped: true, firstMapped),
                ValuablePlanet.MappedValue(planetClass, terraformable, mass, first, firstMapped));
            Assert.Equal(Announced(planetClass, terraformable, mass, first, firstMapped),
                ValuablePlanet.Is(planetClass, terraformable, mass, first, firstMapped));
        }
    }

    [Theory]
    [InlineData("Earthlike body", false, 0.5, false, false, true)]
    [InlineData("Water world", false, 0.8, false, false, true)]
    [InlineData("Ammonia world", false, 0.4, false, false, true)]
    [InlineData("High metal content body", true, 0.4, false, false, true)]   // terraformable
    [InlineData("Rocky body", true, 0.1, false, false, true)]
    [InlineData("High metal content body", false, 0.4, true, true, false)]   // ~150k even first discovered
    [InlineData("Sudarsky class II gas giant", false, 476, true, true, false)]
    [InlineData("Icy body", false, 0.02, true, true, false)]
    public void Rule_KnownPlanets(string planetClass, bool terraformable, double mass, bool first, bool firstMapped,
        bool valuable)
        => Assert.Equal(valuable, ValuablePlanet.Is(planetClass, terraformable, mass, first, firstMapped));

    [Fact]
    public void Body_UsesItsScanFlags_AndAMissingMassAsZero()
    {
        var body = new ExplorerBody { PlanetClass = "High metal content body", MassEm = null, WasDiscovered = false, WasMapped = false };
        Assert.Equal(ValuablePlanet.Is("High metal content body", false, 0, true, true), ValuablePlanet.Is(body));

        body.IsTerraformable = true;
        Assert.True(ValuablePlanet.Is(body));
    }

    private static string Scan(int bodyId, string planetClass, string terraformState = "", string scanType = "Detailed") =>
        $$"""{"timestamp":"2026-12-05T10:0{{bodyId}}:00Z","event":"Scan","ScanType":"{{scanType}}","BodyName":"Sol {{bodyId}}","BodyID":{{bodyId}},"StarSystem":"Sol","SystemAddress":10477373803,"PlanetClass":"{{planetClass}}","TerraformState":"{{terraformState}}","MassEM":0.5,"WasDiscovered":false,"WasMapped":false}""";

    [Fact]
    public void Processor_FlagsTheScansTheVoiceAnnounces()
    {
        var processor = new ExplorerJournalProcessor([]);
        processor.Apply("Scan", Scan(1, "Earthlike body"));
        processor.Apply("Scan", Scan(2, "Icy body"));
        processor.Apply("Scan", Scan(3, "High metal content body", "Terraformable"));
        processor.Apply("Scan", Scan(4, "Water world", scanType: "NavBeaconDetail"));   // never announced, never tracked

        var added = processor.GetChanges().Added.ToDictionary(b => b.BodyId);

        Assert.Equal(new[] { 1, 2, 3 }, added.Keys.Order());
        Assert.True(added[1].IsValuable);
        Assert.False(added[2].IsValuable);
        Assert.True(added[3].IsValuable);
    }

    private sealed class IdleHost(string folder) : IPluginHost
    {
        public event EventHandler? JournalChanged { add { } remove { } }
        public event EventHandler<PluginJournalBatch>? JournalLinesRead { add { } remove { } }

        public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult(folder);
    }

    private static ExplorerBody Stored(int bodyId, string planetClass, bool terraformable = false) => new()
    {
        SystemAddress = 1,
        BodyId = bodyId,
        StarSystem = "Sol",
        BodyName = $"Sol {bodyId}",
        PlanetClass = planetClass,
        IsTerraformable = terraformable,
        MassEm = 0.5,
        WasDiscovered = false,
        WasMapped = false,
        DateScanned = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        IsActive = true
    };

    private Dictionary<int, bool> Flags()
    {
        using var db = _factory.Create();
        return db.Bodies.AsNoTracking().ToDictionary(b => b.BodyId, b => b.IsValuable);
    }

    [Fact]
    public async Task Start_FlagsBodiesStoredBeforeTheColumn_Once()
    {
        await using (var db = _factory.Create())
        {
            await db.Database.MigrateAsync();
            db.Bodies.AddRange(Stored(1, "Earthlike body"), Stored(2, "Icy body"), Stored(3, "Rocky body", terraformable: true));
            await db.SaveChangesAsync();
        }

        var journals = Directory.CreateDirectory(Path.Combine(_folder.FullName, "journals")).FullName;
        using (var sync = new ExplorerSyncService(_factory, new IdleHost(journals)))
        {
            await sync.StartAsync(CancellationToken.None);
            Assert.True(sync.Ready.IsCompletedSuccessfully);
        }

        Assert.Equal(new Dictionary<int, bool> { [1] = true, [2] = false, [3] = true }, Flags());

        // Done once: the next start leaves the rows alone
        await using (var db = _factory.Create())
        {
            await db.Bodies.ExecuteUpdateAsync(s => s.SetProperty(b => b.IsValuable, false));
            Assert.Equal(0, await ExplorerSyncService.BackfillValuableAsync(db, CancellationToken.None));
            Assert.True(await db.Meta.AnyAsync(m => m.Key == ExplorerMeta.ValuableBackfilled));
        }

        Assert.All(Flags().Values, flag => Assert.False(flag));
    }

    [Fact]
    public async Task Backfill_OfAnEmptyDatabase_IsOnlyNoted()
    {
        await using var db = _factory.Create();
        await db.Database.MigrateAsync();

        Assert.Equal(0, await ExplorerSyncService.BackfillValuableAsync(db, CancellationToken.None));
        Assert.True(await db.Meta.AnyAsync(m => m.Key == ExplorerMeta.ValuableBackfilled));
    }

    [Fact]
    public async Task Start_RevaluesBodiesStoredWithTheOldTable_Once()
    {
        await using (var db = _factory.Create())
        {
            await db.Database.MigrateAsync();
            var mapped = Stored(1, "Earthlike body");
            mapped.WasDiscovered = true;
            mapped.WasMapped = true;
            mapped.MassEm = 0.498039;
            mapped.IsMapped = true;
            mapped.IsEfficientMapping = true;
            mapped.Value = 1_126_206;   // the wiki's Beyond 3.3 FSS+DSS
            var unmapped = Stored(2, "Icy body");
            unmapped.WasDiscovered = true;
            unmapped.WasMapped = true;
            unmapped.MassEm = 0.01854;
            unmapped.Value = 500;     // unchanged by Odyssey
            db.Bodies.AddRange(mapped, unmapped);
            await db.SaveChangesAsync();
        }

        var journals = Directory.CreateDirectory(Path.Combine(_folder.FullName, "journals")).FullName;
        using (var sync = new ExplorerSyncService(_factory, new IdleHost(journals)))
        {
            await sync.StartAsync(CancellationToken.None);
            Assert.True(sync.Ready.IsCompletedSuccessfully);
        }

        Assert.Equal(new Dictionary<int, long> { [1] = 1_464_068, [2] = 500 }, Values());

        // Done once: the next start leaves the rows alone
        await using (var db = _factory.Create())
        {
            await db.Bodies.ExecuteUpdateAsync(s => s.SetProperty(b => b.Value, 1));
            Assert.Equal(0, await ExplorerSyncService.RecalculateValuesAsync(db, CancellationToken.None));
            Assert.True(await db.Meta.AnyAsync(m => m.Key == ExplorerMeta.ValuesRecalculated));
        }

        Assert.All(Values().Values, value => Assert.Equal(1, value));
    }

    [Fact]
    public async Task Recalculate_WritesOnlyChangedValues_AndOfAnEmptyDatabaseIsOnlyNoted()
    {
        await using (var db = _factory.Create())
        {
            await db.Database.MigrateAsync();
            Assert.Equal(0, await ExplorerSyncService.RecalculateValuesAsync(db, CancellationToken.None));
            Assert.True(await db.Meta.AnyAsync(m => m.Key == ExplorerMeta.ValuesRecalculated));
            db.Meta.RemoveRange(db.Meta);
            await db.SaveChangesAsync();

            var current = Stored(1, "Rocky body");
            current.Value = BodyValueCatalog.Calculate(current);
            db.Bodies.AddRange(current, Stored(2, "Water world"));
            await db.SaveChangesAsync();
        }

        await using (var db = _factory.Create())
            Assert.Equal(1, await ExplorerSyncService.RecalculateValuesAsync(db, CancellationToken.None));

        await using (var db = _factory.Create())
        {
            var bodies = db.Bodies.AsNoTracking().ToList();
            Assert.All(bodies, b => Assert.Equal(BodyValueCatalog.Calculate(b), b.Value));
            // Only Value was written
            Assert.All(bodies, b => Assert.Equal("Sol", b.StarSystem));
        }
    }

    private Dictionary<int, long> Values()
    {
        using var db = _factory.Create();
        return db.Bodies.AsNoTracking().ToDictionary(b => b.BodyId, b => b.Value);
    }
}
