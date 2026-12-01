using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.State;
using ED.Assistant.Data;
using ED.Assistant.Data.Repository;
using ED.Assistant.Domain.Events;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using EvaluatorEntity = ED.Assistant.Data.Evaluator.Evaluator;

namespace ED.Assistant.Tests.Evaluation;

/// <summary>A species counts in the Evaluator only once all three samples are taken.</summary>
public sealed class EvaluatorSyncServiceTests : IDisposable
{
    private const string Aurasus = "$Codex_Ent_Bacterial_01_Name;";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _services;

    public EvaluatorSyncServiceTests()
    {
        _connection.Open();
        _services = new ServiceCollection()
            .AddDbContext<AppDbContext>(options => options.UseSqlite(_connection))
            .AddScoped(typeof(IRepository<>), typeof(Repository<>))
            .AddScoped<IUnitOfWork, UnitOfWork>()
            .BuildServiceProvider();

        using var scope = _services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    private static string Organic(string time, string scanType) =>
        $$"""{"timestamp":"2026-01-01T10:{{time}}Z","event":"ScanOrganic","ScanType":"{{scanType}}","Genus":"$Codex_Ent_Bacterial_Genus_Name;","Species":"{{Aurasus}}","Body":5,"SystemAddress":1}""";

    private static DateTime At(string time) => DateTime.Parse($"2026-01-01T10:{time}Z").ToUniversalTime();

    private async Task SyncAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        await new EvaluatorSyncService(_services.GetRequiredService<IServiceScopeFactory>()).SyncAsync(state);
    }

    private List<EvaluatorEntity> Unsold()
    {
        using var scope = _services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<AppDbContext>().Evaluators.AsNoTracking().ToList();
    }

    private void AddRow(DateTime created)
    {
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var genus = db.Genuses.Single(g => g.CodexName == Aurasus);
        db.Evaluators.Add(new EvaluatorEntity
        {
            GenusId = genus.Id, SystemAddress = 1, BodyId = 5, DateCreation = created, Total = genus.Value, IsActive = true
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task TwoSamples_AddNothing()
    {
        await SyncAsync(Organic("01:00", "Log"), Organic("02:00", "Sample"));

        Assert.Empty(Unsold());
    }

    [Fact]
    public async Task ThreeSamples_AddOneRow_AtTheAnalyse()
    {
        await SyncAsync(Organic("01:00", "Log"), Organic("02:00", "Sample"), Organic("03:00", "Sample"), Organic("03:00", "Analyse"));

        var row = Assert.Single(Unsold());
        Assert.Equal(At("03:00"), DateTime.SpecifyKind(row.DateCreation, DateTimeKind.Utc));
    }

    [Fact]
    public async Task RowOfAnOlderVersion_AtTheSecondSample_IsRemoved()
    {
        AddRow(At("02:00"));

        await SyncAsync(Organic("01:00", "Log"), Organic("02:00", "Sample"));

        Assert.Empty(Unsold());
    }

    [Fact]
    public async Task RowOfAnOlderVersion_IsReplacedWhenTheSpeciesIsCompleted()
    {
        AddRow(At("02:00"));

        await SyncAsync(Organic("01:00", "Log"), Organic("02:00", "Sample"), Organic("03:00", "Sample"), Organic("03:00", "Analyse"));

        var row = Assert.Single(Unsold());
        Assert.Equal(At("03:00"), DateTime.SpecifyKind(row.DateCreation, DateTimeKind.Utc));
    }

    [Fact]
    public async Task OtherRows_AreKept()
    {
        // A completed sample of the same species, recorded at its Analyse: not the second-sample row
        AddRow(At("00:30"));

        await SyncAsync(Organic("01:00", "Log"), Organic("02:00", "Sample"));

        Assert.Single(Unsold());
    }
}
