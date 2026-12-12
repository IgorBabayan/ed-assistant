using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.Helpers.Evaluator;
using ED.Assistant.Presentation.ViewModels.Evaluator;
using ED.Assistant.Tests.Inventory;
using Genus = ED.Assistant.Data.Biology.Genus;
using EvaluatorEntity = ED.Assistant.Data.Evaluator.Evaluator;

namespace ED.Assistant.Tests.Evaluation;

/// <summary>The redesigned Evaluator: collected species count, species still being sampled are only listed.</summary>
public sealed class EvaluatorPageTests
{
    private const string Tectonicas = "$Codex_Ent_Stratum_07_Name;";

    private static readonly Genus StratumTectonicas = new()
    {
        Id = 2508, Name = "Stratum Tectonicas", Value = 19_010_800, CodexType = "$Codex_Ent_Stratum_Genus_Name;",
        CodexName = Tectonicas, Distance = 500
    };

    private static readonly Genus BacteriumAurasus = new()
    {
        Id = 1201, Name = "Bacterium Aurasus", Value = 1_000_000, CodexType = "$Codex_Ent_Bacterial_Genus_Name;",
        CodexName = "$Codex_Ent_Bacterial_01_Name;", Distance = 500
    };

    private static string Line(string time, string scanType, string species = Tectonicas, int body = 2) =>
        $$"""{"timestamp":"2026-12-01T13:{{time}}Z","event":"ScanOrganic","ScanType":"{{scanType}}","Genus":"g","Species":"{{species}}","Body":{{body}},"SystemAddress":7}""";

    private static async Task<JournalState> StateAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(
        [
            """{"timestamp":"2026-12-01T13:00:00Z","event":"FSDJump","StarSystem":"Byeia Aod ZB-F c11-8","SystemAddress":7}""",
            """{"timestamp":"2026-12-01T13:00:10Z","event":"Scan","BodyID":2,"BodyName":"Byeia Aod ZB-F c11-8 2","SystemAddress":7,"PlanetClass":"High metal content body","WasFootfalled":false}""",
            .. lines
        ]));
        return state;
    }

    [Fact]
    public async Task TwoOfThreeSamples_IsInProgress_NotCollected()
    {
        var state = await StateAsync(Line("50:00", "Log"), Line("52:00", "Sample"));

        var row = Assert.Single(EvaluatorRows.InProgress(state, [StratumTectonicas]));

        Assert.False(row.IsCollected);
        Assert.Equal(2, row.Samples);
        Assert.Equal("In progress 2/3", row.StatusText);
        Assert.Equal(5, row.Multiplier); // first footfall on body 2
        Assert.Equal(95_054_000, row.Total);
        Assert.Equal("500 m", row.Distance);
    }

    [Fact]
    public async Task DiscardedSpecies_IsNoLongerInProgress()
    {
        // Logging Bacterium Aurasus throws the two Tectonicas samples away
        var state = await StateAsync(Line("50:00", "Log"), Line("52:00", "Sample"),
            Line("53:00", "Log", BacteriumAurasus.CodexName));

        var row = Assert.Single(EvaluatorRows.InProgress(state, [StratumTectonicas, BacteriumAurasus]));

        Assert.Equal("Bacterium Aurasus", row.Name);
        Assert.Equal(1, row.Samples);
    }

    [Fact]
    public async Task CompletedSpecies_IsNotInProgress()
    {
        var state = await StateAsync(Line("50:00", "Log"), Line("52:00", "Sample"), Line("54:00", "Sample"), Line("54:00", "Analyse"));

        Assert.Empty(EvaluatorRows.InProgress(state, [StratumTectonicas]));
    }

    [Theory]
    [InlineData(new[] { "Log" }, 1)]
    [InlineData(new[] { "Log", "Sample" }, 2)]
    [InlineData(new[] { "Log", "Sample", "Sample" }, 2)]
    [InlineData(new[] { "Log", "Sample", "Sample", "Analyse" }, 3)]
    [InlineData(new[] { "Log", "Sample", "Sample", "Analyse", "Log" }, 1)]
    public void SampleCount(string[] scans, int samples)
        => Assert.Equal(samples, EvaluatorRows.SampleCount(scans.Select(s => new ScanOrganicEvent { ScanType = s })));

    [Fact]
    public void FromEntity_IsCollected()
    {
        var row = EvaluatorRows.FromEntity(new EvaluatorEntity
        {
            Id = 4, Genus = BacteriumAurasus, GenusId = 1201, HasFirstFootStep = true, Total = 5_000_000,
            DateCreation = new DateTime(2026, 12, 1, 11, 54, 0)
        });

        Assert.True(row.IsCollected);
        Assert.Equal("Collected", row.StatusText);
        Assert.Equal("×5", row.MultiplierText);
        Assert.Equal(4_000_000, row.Bonus);
        Assert.Equal("5 M", row.TotalText);
        Assert.Equal(1201, row.GenusId);
    }

    private static EvaluatorRowViewModel Collected(string name, decimal value, int multiplier, int id) => new()
    {
        Key = $"db:{id}", Name = name, Samples = 3, BaseValue = value, Multiplier = multiplier, Total = value * multiplier,
        Date = new DateTime(2026, 12, 1, 10, id, 0, DateTimeKind.Utc)
    };

    private static EvaluatorRowViewModel InProgress(string name, decimal value, int samples) => new()
    {
        Key = "progress:" + name, Name = name, Samples = samples, BaseValue = value, Multiplier = 5, Total = value * 5
    };

    [Fact]
    public void Apply_FiltersAndSorts()
    {
        EvaluatorRowViewModel[] rows =
        [
            Collected("Bacterium Aurasus", 1_000_000, 5, 1),
            Collected("Bacterium Cerbrus", 1_689_800, 1, 2),
            InProgress("Stratum Tectonicas", 19_010_800, 2)
        ];

        Assert.Equal(new[] { "Stratum Tectonicas", "Bacterium Aurasus", "Bacterium Cerbrus" },
            EvaluatorRows.Apply(rows, EvaluatorRows.FilterAll, null, EvaluatorRows.SortTotal).Select(r => r.Name));
        Assert.Equal(new[] { "Bacterium Cerbrus", "Bacterium Aurasus" },
            EvaluatorRows.Apply(rows, EvaluatorRows.FilterCollected, null, EvaluatorRows.SortBase).Select(r => r.Name));
        Assert.Equal(new[] { "Stratum Tectonicas" },
            EvaluatorRows.Apply(rows, EvaluatorRows.FilterInProgress, null, null).Select(r => r.Name));
        Assert.Equal(new[] { "Bacterium Cerbrus" },
            EvaluatorRows.Apply(rows, null, "cerb", null).Select(r => r.Name));
        Assert.Equal(new[] { "Bacterium Cerbrus", "Bacterium Aurasus", "Stratum Tectonicas" },
            EvaluatorRows.Apply(rows, null, null, EvaluatorRows.SortNewest).Select(r => r.Name));
    }

    [Fact]
    public void Page_CountsOnlyCollectedSpeciesInTheValues()
    {
        using var vm = CreateViewModel();

        vm.Apply(
            [Collected("Bacterium Aurasus", 1_000_000, 5, 1)],
            [InProgress("Stratum Tectonicas", 19_010_800, 2)]);

        Assert.Equal(2, vm.SpeciesCount);
        Assert.Equal("1 collected • 1 in progress", vm.SpeciesCaption);
        Assert.Equal("5 / 6", vm.SamplesText);
        Assert.Equal("83%", vm.SamplesPercentText);
        Assert.Equal("1 M", vm.BaseValueText);
        Assert.Equal("4 M", vm.BonusText);
        Assert.Equal("5 M", vm.TotalText);
        Assert.Equal(1, vm.FirstFootStepCount);
        Assert.Equal("In progress (1)", vm.InProgressFilterText);
    }

    [Fact]
    public void Page_SelectsTheFirstRow_AndFiltersWithTheTabs()
    {
        using var vm = CreateViewModel();
        vm.Apply(
            [Collected("Bacterium Aurasus", 1_000_000, 5, 1)],
            [InProgress("Stratum Tectonicas", 19_010_800, 2)]);

        Assert.Equal("Stratum Tectonicas", vm.SelectedRow?.Name);

        vm.ShowFilterCommand.Execute(EvaluatorRows.FilterCollected);

        Assert.True(vm.IsCollectedFilter);
        Assert.Equal(new[] { "Bacterium Aurasus" }, vm.Items.Select(r => r.Name));
        Assert.Equal("Bacterium Aurasus", vm.SelectedRow?.Name);

        vm.ShowFilterCommand.Execute("nonsense");

        Assert.True(vm.IsAllFilter);
        Assert.Equal(2, vm.Items.Count);
    }

    [Fact]
    public void Page_Empty()
    {
        using var vm = CreateViewModel();

        vm.Apply([], []);

        Assert.False(vm.HasItems);
        Assert.False(vm.HasSelection);
        Assert.Equal("—", vm.TotalText);
        Assert.Equal("0 / 0", vm.SamplesText);
    }

    // The database is not touched by Apply: no scope factory needed
    private static EvaluatorViewModel CreateViewModel() => new(new NoopLoader(), PageServices.StateStore(),
        PageServices.Cache(), null!, new NoImports(), new NoSync(), new Catalog());

    private sealed class NoImports : IEvaluatorImportService
    {
        public event EventHandler<EvaluatorImportResult>? Imported { add { } remove { } }
        public Task<EvaluatorImportResult> ImportAsync(string logFolder, CancellationToken cancellationToken = default)
            => Task.FromResult(new EvaluatorImportResult(logFolder, 0));
    }

    private sealed class NoSync : IEvaluatorSyncService
    {
        public event EventHandler? DataChanged { add { } remove { } }
        public Task SyncAsync(JournalState state, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Catalog : IGenusCatalog
    {
        public Task<IReadOnlyList<Genus>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<Genus>>([StratumTectonicas, BacteriumAurasus]);

        public Task<IReadOnlyDictionary<string, Genus>> GetByCodexNameAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, Genus>>(new Dictionary<string, Genus>());
    }
}
