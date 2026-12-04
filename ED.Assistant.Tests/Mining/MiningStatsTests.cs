using System.Text.Json;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Mining;

namespace ED.Assistant.Tests.Mining;

public sealed class MiningStatsTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    internal static readonly DateTime Start = new(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);

    internal const string Platinum =
        """{"timestamp":"2026-01-01T10:00:00Z","event":"ProspectedAsteroid","Materials":[{"Name":"Bauxite","Proportion":12.5},{"Name":"platinum","Name_Localised":"Platinum","Proportion":32.27},{"Name":"Cobalt","Proportion":8.0}],"Content":"$AsteroidMaterialContent_High;","Content_Localised":"Material Content: High","Remaining":100.0}""";

    internal const string Motherlode =
        """{"timestamp":"2026-01-01T10:01:00Z","event":"ProspectedAsteroid","Materials":[{"Name":"Bauxite","Proportion":20.0}],"MotherlodeMaterial":"Alexandrite","Content":"$AsteroidMaterialContent_Medium;","Content_Localised":"Material Content: Medium","Remaining":100.0}""";

    internal const string Dull =
        """{"timestamp":"2026-01-01T10:02:00Z","event":"ProspectedAsteroid","Materials":[{"Name":"Bauxite","Proportion":40.0},{"Name":"Gold","Proportion":9.0}],"Content":"$AsteroidMaterialContent_Low;","Content_Localised":"Material Content: Low","Remaining":75.0}""";

    internal static Prospect Read(string line) => Prospect.From(JsonSerializer.Deserialize<ProspectedAsteroidEvent>(line, Options)!);

    [Fact]
    public void Prospect_SortsMaterials_AndMarksTheValuableOnes()
    {
        var prospect = Read(Platinum);

        Assert.Equal(new[] { "Platinum", "Bauxite", "Cobalt" }, prospect.Materials.Select(m => m.Name));
        Assert.True(prospect.Materials[0].IsValuable);
        Assert.False(prospect.Materials[1].IsValuable);
        Assert.Equal("High", prospect.Content);
        Assert.Equal(100, prospect.Remaining);
        Assert.False(prospect.HasMotherlode);
        Assert.Equal("Platinum", prospect.BestValuable?.Name);
        Assert.True(prospect.IsWorthAnnouncing);
    }

    [Fact]
    public void Motherlode_IsAlwaysWorthAnnouncing()
    {
        var prospect = Read(Motherlode);

        Assert.True(prospect.HasMotherlode);
        Assert.Equal("Alexandrite", prospect.Motherlode);
        Assert.Equal("Medium", prospect.Content);
        Assert.True(prospect.IsWorthAnnouncing);
    }

    [Fact]
    public void ValuableBelowTheThreshold_IsNotAnnounced()
    {
        var prospect = Read(Dull);

        Assert.Equal("Gold", prospect.BestValuable?.Name);
        Assert.False(prospect.IsWorthAnnouncing);
        Assert.Equal("Low", prospect.Content);
    }

    [Fact]
    public void Counters_FollowTheEvents()
    {
        var stats = MiningStats.Empty
            .WithLimpets(20)
            .WithLaunch("Prospector")
            .WithLaunch("Collection")
            .WithLaunch("Repair")
            .WithProspect(Read(Platinum))
            .WithProspect(Read(Motherlode))
            .WithRefined(Start.AddMinutes(5), "Platinum")
            .WithRefined(Start.AddMinutes(6), "Platinum")
            .WithRefined(Start.AddMinutes(7), "Painite")
            .WithCracked(Start.AddMinutes(8));

        Assert.True(stats.HasActivity);
        Assert.Equal(Start, stats.Start);
        Assert.Equal(Start.AddMinutes(8), stats.LastActivity);
        Assert.Equal(2, stats.Prospected);
        Assert.Equal(1, stats.Motherlodes);
        Assert.Equal(1, stats.Cracked);
        Assert.Equal(1, stats.ProspectorsLaunched);
        Assert.Equal(1, stats.CollectorsLaunched);
        Assert.Equal(17, stats.Limpets);
        Assert.Equal(3, stats.RefinedTotal);
        Assert.Equal(new[] { "Platinum", "Painite" }, stats.RefinedByTons().Select(p => p.Key));
        Assert.Equal("Alexandrite", stats.LastProspect?.Motherlode);
    }

    [Fact]
    public void Limpets_StayUnknownUntilTheHoldIsListed()
    {
        var stats = MiningStats.Empty.WithLaunch("Prospector").WithLimpetChange(10);

        Assert.Null(stats.Limpets);
        Assert.Equal(12, stats.WithLimpets(10).WithLimpetChange(4).WithLimpetChange(-2).Limpets);
        Assert.Equal(0, MiningStats.Empty.WithLimpets(1).WithLaunch("Collection").WithLaunch("Collection").Limpets);
    }

    [Fact]
    public void TonsPerHour_AfterFiveMinutes()
    {
        var stats = MiningStats.Empty
            .WithRefined(Start, "Platinum")
            .WithRefined(Start.AddMinutes(1), "Platinum");

        Assert.Null(stats.TonsPerHour(Start.AddMinutes(4)));
        Assert.Equal(4, stats.TonsPerHour(Start.AddMinutes(30)));
        Assert.Null(MiningStats.Empty.TonsPerHour(Start.AddHours(1)));
    }

    [Fact]
    public void Restart_KeepsOnlyTheLimpets()
    {
        var stats = MiningStats.Empty.WithLimpets(8).WithProspect(Read(Platinum));

        var restarted = stats.Restart();

        Assert.False(restarted.HasActivity);
        Assert.Equal(0, restarted.Prospected);
        Assert.Equal(8, restarted.Limpets);
        Assert.Same(MiningStats.Empty, MiningStats.Empty.Restart());
    }

    [Theory]
    [InlineData("$painite_name;", null, "Painite", true)]
    [InlineData("platinum", "Platinum", "Platinum", true)]
    [InlineData("LowTemperatureDiamond", null, "Low Temperature Diamonds", true)]
    [InlineData("opal", null, "Void Opals", true)]
    [InlineData("bauxite", null, "Bauxite", false)]
    public void Materials_NameAndValue(string symbol, string? localised, string name, bool valuable)
    {
        Assert.Equal(name, MiningMaterials.Display(symbol, localised));
        Assert.Equal(valuable, MiningMaterials.IsValuable(symbol));
    }
}
