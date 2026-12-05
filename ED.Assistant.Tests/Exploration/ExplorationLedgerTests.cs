using System.Text.Json;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Exploration;

namespace ED.Assistant.Tests.Exploration;

/// <summary>The cartographic data carried: scanned, mapped, sold and lost.</summary>
public sealed class ExplorationLedgerTests
{
    private static readonly DateTime Login = new(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);

    private static ScanEvent Planet(long system, int body, string systemName = "A", string planetClass = "High metal content body",
        double mass = 1.0, DateTime? at = null, string scanType = "Detailed") => new()
    {
        Timestamp = at ?? Login.AddMinutes(1),
        SystemAddress = system,
        BodyId = body,
        StarSystem = systemName,
        PlanetClass = planetClass,
        MassEM = mass,
        ScanType = scanType
    };

    private static BodyEstimate Estimate(ScanEvent scan) => BodyValues.Estimate(scan)!.Value;

    [Fact]
    public void Scan_CarriesTheBodysScanValue_Once()
    {
        var scan = Planet(1, 2);

        var ledger = ExplorationLedger.Empty.Scanned(scan);
        var again = ledger.Scanned(Planet(1, 2, at: Login.AddHours(1)));

        Assert.Equal(1, ledger.Count);
        Assert.Equal(Estimate(scan).ScanValue, ledger.Total);
        Assert.Same(ledger, again);
        Assert.Equal(scan.Timestamp, ledger.Find(1, 2)!.Value.Taken);
    }

    [Fact]
    public void NavBeaconData_AndBelts_AreWorthNothing()
    {
        var ledger = ExplorationLedger.Empty
            .Scanned(Planet(1, 2, scanType: "NavBeaconDetail"))
            .Scanned(Planet(1, 3, planetClass: ""));

        Assert.Same(ExplorationLedger.Empty, ledger);
        Assert.Equal(0, ledger.Total);
    }

    [Fact]
    public void Mapping_RaisesTheBodyToItsMappedValue()
    {
        var scan = Planet(1, 2);

        var ledger = ExplorationLedger.Empty.Scanned(scan).Mapped(Login.AddMinutes(5), 1, 2);

        Assert.Equal(Estimate(scan).MappedValue, ledger.Total);
        Assert.True(ledger.Find(1, 2)!.Value.IsMapped);
        Assert.Same(ledger, ledger.Mapped(Login.AddMinutes(6), 1, 2));
    }

    [Fact]
    public void MappedBeforeItsScan_GetsTheMappedValueFromTheScan()
    {
        var scan = Planet(1, 2, at: Login.AddMinutes(6));

        var mapped = ExplorationLedger.Empty.Mapped(Login.AddMinutes(5), 1, 2);
        var ledger = mapped.Scanned(scan);

        Assert.Equal(0, mapped.Total);
        Assert.Equal(Estimate(scan).MappedValue, ledger.Total);
        Assert.Equal(Login.AddMinutes(5), ledger.Find(1, 2)!.Value.Taken);
        Assert.Equal("A", ledger.Find(1, 2)!.Value.System);
    }

    [Fact]
    public void Sale_DropsTheSystemsSold_AndTheyAreNotCountedAgain()
    {
        var b = Planet(2, 1, systemName: "B");
        var ledger = ExplorationLedger.Empty.Scanned(Planet(1, 1)).Scanned(b);

        var sold = ledger.Sold(["a"]);

        Assert.Equal(1, sold.Count);
        Assert.Equal(Estimate(b).ScanValue, sold.Total);
        Assert.Same(sold, sold.Scanned(Planet(1, 1, at: Login.AddDays(1))));
        Assert.Same(sold, sold.Sold(["Elsewhere"]));
    }

    [Fact]
    public void SaleNamingNoSystem_SellsEverything()
    {
        var ledger = ExplorationLedger.Empty.Scanned(Planet(1, 1)).Scanned(Planet(2, 1, systemName: "B"));

        var sold = ledger.Sold(null);

        Assert.Equal(0, sold.Count);
        Assert.Equal(0, sold.Total);
    }

    [Fact]
    public void Death_LosesTheData_WhichCanBeScannedAgain()
    {
        var scan = Planet(1, 1);
        var lost = ExplorationLedger.Empty.Scanned(scan).Lost();

        Assert.Equal(0, lost.Total);
        Assert.Equal(Estimate(scan).ScanValue, lost.Scanned(scan).Total);
        Assert.Same(ExplorationLedger.Empty, ExplorationLedger.Empty.Lost());
    }

    [Fact]
    public void ValueBySession_PlacesEachBodyInTheSessionThatScannedIt()
    {
        var early = Planet(1, 1, at: Login.AddMinutes(10));
        var late = Planet(1, 2, at: Login.AddDays(1).AddMinutes(10));
        var beforeAll = Planet(1, 3, at: Login.AddDays(-1));
        var ledger = ExplorationLedger.Empty.Scanned(early).Scanned(late).Scanned(beforeAll);

        // Newest first
        var values = ledger.ValueBySession([Login.AddDays(1), Login]);

        Assert.Equal(new[] { Estimate(late).ScanValue, Estimate(early).ScanValue }, values);
        Assert.Empty(ledger.ValueBySession([]));
    }

    [Fact]
    public void SoldSystems_ReadBothSaleShapes()
    {
        var single = JsonSerializer.Deserialize<SellExplorationDataEvent>(
            """{"event":"SellExplorationData","Systems":["A","B"],"Discovered":["B"],"TotalEarnings":500}""")!;
        var multi = JsonSerializer.Deserialize<SellExplorationDataEvent>(
            """{"event":"MultiSellExplorationData","Discovered":[{"SystemName":"C","NumBodies":3},{"SystemName":"D","NumBodies":1}],"TotalEarnings":900}""")!;
        var none = JsonSerializer.Deserialize<SellExplorationDataEvent>("""{"event":"SellExplorationData","TotalEarnings":1}""")!;

        Assert.Equal(new[] { "A", "B" }, single.SoldSystems()!.Order());
        Assert.Equal(new[] { "C", "D" }, multi.SoldSystems()!.Order());
        Assert.Null(none.SoldSystems());
    }
}
