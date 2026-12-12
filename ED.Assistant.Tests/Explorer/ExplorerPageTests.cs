using ED.Assistant.Plugins;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Services;
using ED.Assistant.Plugins.Explorer.Valuation;
using ED.Assistant.Plugins.Explorer.ViewModels;
using Material.Icons;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Tests.Explorer;

/// <summary>The redesigned Explorer page: body groups, scan types, search, sort and pages in SQL.</summary>
public sealed class ExplorerPageTests : IDisposable
{
    private static readonly HashSet<ScanKind> AllKinds = [.. ExplorerQuery.AllScanKinds];

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-explorer-");
    private readonly ExplorerDbFactory _factory;

    public ExplorerPageTests()
    {
        _factory = new ExplorerDbFactory(Path.Combine(_folder.FullName, "explorer.db"));
        using var db = _factory.Create();
        db.Database.Migrate();

        db.Bodies.AddRange(
            Body(1, "Byeia Aod FV-G b24-2 1", "High metal content body", 428_264, terraformable: true, mapped: true, firstDiscovery: true),
            Body(2, "Byeia Aod ZB-F c11-8 3", "High metal content body", 169_171, mapped: true, firstDiscovery: true),
            Body(3, "Byeia Aod ZB-F c11-8 8", "Icy body", 1_300, firstDiscovery: true),
            Body(4, "Byeia Aod ZB-F c11-8 4", "Rocky ice body", 1_300, firstDiscovery: true),
            Body(5, "Sol 3", "Earthlike body", 270_290),
            Body(6, "Sold 1", "Icy body", 500, active: false));
        db.SaveChanges();
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _folder.Delete(recursive: true);
    }

    private static ExplorerBody Body(int id, string name, string planetClass, long value, bool terraformable = false,
        bool mapped = false, bool firstDiscovery = false, bool active = true)
    {
        var body = NewBody(id, name, planetClass, value, terraformable, mapped, firstDiscovery, active);
        body.IsValuable = ValuablePlanet.Is(body);
        return body;
    }

    private static ExplorerBody NewBody(int id, string name, string planetClass, long value, bool terraformable,
        bool mapped, bool firstDiscovery, bool active) => new()
    {
        Id = id,
        SystemAddress = 1,
        BodyId = id,
        StarSystem = "Byeia",
        BodyName = name,
        PlanetClass = planetClass,
        IsTerraformable = terraformable,
        WasDiscovered = !firstDiscovery,
        WasMapped = !firstDiscovery,
        IsMapped = mapped,
        IsEfficientMapping = true,
        DateScanned = new DateTime(2026, 12, 1, 13, id, 0, DateTimeKind.Utc),
        IsActive = active,
        Value = value
    };

    private string[] Names(ExplorerFilter filter)
    {
        using var db = _factory.Create();
        var active = db.Bodies.AsNoTracking().Where(x => x.IsActive);
        return [.. ExplorerQuery.Sort(ExplorerQuery.Filter(active, filter), filter.Sort).Select(x => x.BodyName)];
    }

    private static ExplorerFilter Filter(string? search = null, string category = ExplorerCategories.All,
        IReadOnlySet<ScanKind>? kinds = null, string sort = ExplorerQuery.SortValue) =>
        new(search, category, kinds ?? AllKinds, sort);

    [Fact]
    public void Default_IsEveryUnsoldBodyByValue()
        => Assert.Equal(new[] { "Byeia Aod FV-G b24-2 1", "Sol 3", "Byeia Aod ZB-F c11-8 3", "Byeia Aod ZB-F c11-8 8", "Byeia Aod ZB-F c11-8 4" },
            Names(Filter()));

    [Theory]
    [InlineData(ExplorerCategories.HighMetal, new[] { "Byeia Aod FV-G b24-2 1", "Byeia Aod ZB-F c11-8 3" })]
    [InlineData(ExplorerCategories.Icy, new[] { "Byeia Aod ZB-F c11-8 8" })]
    [InlineData(ExplorerCategories.Rocky, new[] { "Byeia Aod ZB-F c11-8 4" })]
    [InlineData(ExplorerCategories.EarthlikeWater, new[] { "Sol 3" })]
    // As announced: the terraformable HMC and the Earth-like world, not the plain HMC
    [InlineData(ExplorerCategories.ValuablePlanets, new[] { "Byeia Aod FV-G b24-2 1", "Sol 3" })]
    [InlineData(ExplorerCategories.GasGiants, new string[0])]
    public void Category(string category, string[] names)
        => Assert.Equal(names, Names(Filter(category: category)));

    [Fact]
    public void ScanKinds()
    {
        Assert.Equal(new[] { "Byeia Aod FV-G b24-2 1", "Byeia Aod ZB-F c11-8 3" },
            Names(Filter(kinds: new HashSet<ScanKind> { ScanKind.FssFirstDiscoveryDss })));
        Assert.Equal(new[] { "Sol 3" }, Names(Filter(kinds: new HashSet<ScanKind> { ScanKind.Fss })));
        Assert.Empty(Names(Filter(kinds: new HashSet<ScanKind>())));
    }

    [Fact]
    public void Search_IgnoresCase_AndKeepsWildcardsLiteral()
    {
        Assert.Equal(new[] { "Byeia Aod ZB-F c11-8 3", "Byeia Aod ZB-F c11-8 4", "Byeia Aod ZB-F c11-8 8" },
            Names(Filter(search: "zb-f", sort: ExplorerQuery.SortName)));
        Assert.Empty(Names(Filter(search: "%")));
        Assert.Empty(Names(Filter(search: "_")));
    }

    [Fact]
    public void Sort_Newest()
        => Assert.Equal("Sol 3", Names(Filter(sort: ExplorerQuery.SortNewest))[0]);

    [Fact]
    public void Categories_MatchTheirJournalClasses()
    {
        Assert.True(ExplorerCategories.Contains(ExplorerCategories.All, "anything", isValuable: false));
        Assert.True(ExplorerCategories.Contains(ExplorerCategories.GasGiants, "Sudarsky class III gas giant", isValuable: false));
        Assert.False(ExplorerCategories.Contains(ExplorerCategories.Icy, "Rocky ice body", isValuable: true));
        Assert.True(ExplorerCategories.Contains(ExplorerCategories.EarthlikeWater, "Water world", isValuable: false));
        Assert.Null(ExplorerCategories.ClassesOf(ExplorerCategories.All));
    }

    [Fact]
    public void ValuablePlanets_IsTheAnnouncedFlag_NotAClass()
    {
        Assert.True(ExplorerCategories.Contains(ExplorerCategories.ValuablePlanets, "Rocky body", isValuable: true));
        Assert.False(ExplorerCategories.Contains(ExplorerCategories.ValuablePlanets, "Earthlike body", isValuable: false));
        Assert.Null(ExplorerCategories.ClassesOf(ExplorerCategories.ValuablePlanets));
        Assert.Equal(MaterialIconKind.DiamondStone, ExplorerCategories.Icon(ExplorerCategories.ValuablePlanets));
        Assert.Contains(ExplorerCategories.ValuablePlanets, ExplorerCategories.Keys);
    }

    [Fact]
    public void ValuablePlanets_KeepsTheScanAndSearchFilters()
    {
        Assert.Equal(new[] { "Byeia Aod FV-G b24-2 1" },
            Names(Filter(category: ExplorerCategories.ValuablePlanets, kinds: new HashSet<ScanKind> { ScanKind.FssFirstDiscoveryDss })));
        Assert.Equal(new[] { "Sol 3" }, Names(Filter(search: "sol", category: ExplorerCategories.ValuablePlanets)));
    }

    private sealed class IdleHost : IPluginHost
    {
        public event EventHandler? JournalChanged { add { } remove { } }
        public event EventHandler<PluginJournalBatch>? JournalLinesRead { add { } remove { } }

        public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(string.Empty);
    }

    [Fact]
    public void Page_OpensOnEarthlikeAndWater_NewestFirst()
    {
        using var sync = new ExplorerSyncService(_factory, new IdleHost());
        using var vm = new ExplorerViewModel(_factory, sync);

        Assert.Equal(ExplorerCategories.EarthlikeWater, vm.SelectedCategory);
        Assert.Equal(ExplorerQuery.SortNewest, vm.SelectedSort);
        Assert.Equal(ExplorerCategories.EarthlikeWater, vm.Categories.Single(c => c.IsSelected).Key);
        Assert.Contains(vm.Categories, c => c.Key == ExplorerCategories.ValuablePlanets);
    }

    [Theory]
    [InlineData(1, 1, new[] { 1 })]
    [InlineData(1, 5, new[] { 1, 2, 3 })]
    [InlineData(3, 5, new[] { 1, 2, 3, 4, 5 })]
    [InlineData(9, 10, new[] { 7, 8, 9, 10 })]
    public void PagerNumbers(int current, int count, int[] numbers)
        => Assert.Equal(numbers, ExplorerViewModel.PagerNumbers(current, count, 2));

    [Fact]
    public void Row_HasAPlanetPictureAndTypeGlyph()
    {
        var row = ExplorerItemViewModel.From(Body(1, "B", "High metal content body", 428_264, terraformable: true, mapped: true, firstDiscovery: true), 7, true);

        Assert.Equal(7, row.Number);
        Assert.True(row.IsTop);
        Assert.Equal(BodyKinds.HighMetal, row.Kind);
        Assert.Equal(MaterialIconKind.Atom, row.KindIcon);
        Assert.Equal("High Metal Content Planet (TF)", row.Type);
        Assert.Equal("FSS + FD + DSS", row.Scan);
        Assert.Equal("428,264", row.Value);
    }

    [Theory]
    [InlineData(1_971_272, false, true)]  // terraformable HMC, mapped
    [InlineData(1_557_130, false, true)]
    [InlineData(1_500_001, false, true)]  // more than 1.5 million: green
    [InlineData(1_500_000, true, false)]  // 1.5 million itself: yellow
    [InlineData(1_199_337, true, false)]  // water world, mapped
    [InlineData(1_000_000, true, false)]  // a million itself: yellow
    [InlineData(999_999, false, false)]
    [InlineData(426_264, false, false)]   // terraformable HMC, not mapped: white
    [InlineData(259_343, false, false)]   // water world, not mapped
    [InlineData(0, false, false)]
    public void Row_ValueColor_DependsOnValueOnly(long value, bool yellow, bool green)
    {
        var body = Body(1, "B", "High metal content body", value, terraformable: true);
        var row = ExplorerItemViewModel.From(body, 2, false);

        Assert.Equal(yellow, row.IsHighValue);
        Assert.Equal(green, row.IsVeryHighValue);
        Assert.Equal(1_000_000, ExplorerItemViewModel.HighValue);
        Assert.Equal(1_500_000, ExplorerItemViewModel.VeryHighValue);
    }

    [Theory]
    [InlineData("Earthlike body", 259_343)]
    [InlineData("Water world", 426_264)]
    public void Row_TopOrEarthlike_UnderAMillion_StaysWhite(string planetClass, long value)
    {
        var row = ExplorerItemViewModel.From(Body(1, "B", planetClass, value), 1, true);

        Assert.True(row.IsTop);
        Assert.False(row.IsHighValue);
        Assert.False(row.IsVeryHighValue);
    }

    // Before every Body(...) scan (13:01 and later)
    private static readonly DateTime SessionStart = new(2026, 12, 1, 13, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(true)]   // first discovered and first mapped
    [InlineData(false)]  // already discovered and mapped by someone else
    public void Row_ValuablePlanet_FoundThisSession_NotMappedYet_IsMarkedNew(bool firstDiscovery)
    {
        var body = Body(1, "Schee Flyuae GC-I c24-443 2", "Water world", 259_343, firstDiscovery: firstDiscovery);

        var row = ExplorerItemViewModel.From(body, 1, false, SessionStart);

        Assert.True(body.IsValuable);
        Assert.True(row.IsNew);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Row_ValuablePlanet_MappedWithTheDss_IsNotMarkedNew(bool firstDiscovery)
    {
        var body = Body(1, "Schee Flyuae GC-I c24-443 2", "Water world", 1_199_337, mapped: true, firstDiscovery: firstDiscovery);

        var row = ExplorerItemViewModel.From(body, 1, false, SessionStart);

        Assert.True(body.IsValuable);
        Assert.False(row.IsNew);
    }

    [Fact]
    public void Row_ValuablePlanet_FromAnEarlierSession_IsNotMarkedNew()
    {
        var body = Body(1, "Schee Flyuae GC-I c24-443 2", "Water world", 259_343, firstDiscovery: true);

        Assert.False(ExplorerItemViewModel.From(body, 1, false, body.DateScanned.AddSeconds(1)).IsNew);
        Assert.False(ExplorerItemViewModel.From(body, 1, false).IsNew);   // no LoadGame read yet
    }

    [Fact]
    public void Row_OrdinaryBody_IsNotMarkedNew()
    {
        var body = Body(1, "B", "Icy body", 1_300, firstDiscovery: true);

        var row = ExplorerItemViewModel.From(body, 1, false, SessionStart);

        Assert.False(body.IsValuable);
        Assert.False(row.IsNew);
    }

    [Theory]
    [InlineData(true, false, 0, true)]     // valuable, not mapped, scanned at the session start
    [InlineData(true, false, 60, true)]    // ... and after it
    [InlineData(true, false, -60, false)]  // an earlier session's find
    [InlineData(true, true, 60, false)]    // mapped with the DSS
    [InlineData(false, false, 60, false)]  // not valuable
    public void IsNewValuable_IsValuableNotMappedAndFoundThisSession(bool valuable, bool mapped, int scannedAfter, bool isNew)
    {
        var body = new ExplorerBody
        {
            IsValuable = valuable,
            IsMapped = mapped,
            // As SQLite returns it: Kind=Unspecified
            DateScanned = DateTime.SpecifyKind(SessionStart.AddSeconds(scannedAfter), DateTimeKind.Unspecified)
        };

        Assert.Equal(isNew, ExplorerItemViewModel.IsNewValuable(body, SessionStart));
        Assert.False(ExplorerItemViewModel.IsNewValuable(body, null));
    }

    [Fact]
    public void Row_FirstMappedOnly_TipSaysFirstMapped()
    {
        var body = Body(1, "B", "Earthlike body", 3_555_753, mapped: true, firstDiscovery: false);
        body.WasMapped = false;

        var row = ExplorerItemViewModel.From(body, 1, false);

        Assert.Equal("FSS + DSS", row.Scan);
        Assert.Equal("Scanned and mapped, first mapped (not first discovered)", row.ScanTip);
    }
}
