using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Carrier;
using ED.Assistant.Plugins.MarketConnector.Frontier;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>The fleet carrier from CAPI's /fleetcarrier: read when its screen opens, kept between runs.</summary>
public sealed class FleetCarrierTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);

    // "My Carrier" hex-encoded, numbers partly as strings, sales as an object keyed by id: as CAPI sends them
    internal const string Sample = """
        {"name":{"callsign":"X9Z-12X","vanityName":"4D792043617272696572","filteredVanityName":"MY CARRIER"},
         "currentStarSystem":"Colonia","balance":"1500000000","fuel":"650","state":"normalOperation","dockingAccess":"squadronfriends",
         "finance":{"bankBalance":1500000000,"bankReservedBalance":250000000},
         "capacity":{"shipPacks":2,"modulePacks":4,"freeSpace":21000,"cargoForSale":500,"cargoNotForSale":1200},
         "cargo":[{"commodity":"Tritium","locName":"Tritium","qty":1000,"value":50000000,"stolen":false,"mission":false},
                  {"commodity":"Gold","locName":"Gold","qty":200,"value":9000000,"stolen":false,"mission":false},
                  {"commodity":"Tritium","locName":"Tritium","qty":500,"value":25000000,"stolen":false,"mission":false}],
         "orders":{"commodities":{"sales":{"128049202":{"name":"Gold","stock":200,"price":9500,"blackmarket":false}},
                                  "purchases":[{"name":"Steel","total":5000,"outstanding":1200,"price":4500}]}}}
        """;

    internal static JsonObject SampleJson() => JsonNode.Parse(Sample)!.AsObject();

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-carrier-");
    private readonly FakeJournalHost _host = new();
    private readonly ManualTime _time = new(Now);
    private readonly FakeSession _session = new();
    private readonly FakeCapi _capi = new FakeCapi().Answer(CapiClient.FleetCarrier, SampleJson().ToJsonString());

    private string Cache => Path.Combine(_folder.FullName, CarrierDataService.FileName);

    public void Dispose() => _folder.Delete(recursive: true);

    private CarrierDataService Service() => new(_host, _session, _capi, Cache, _time);

    [Fact]
    public void Capi_IsRead()
    {
        var carrier = FleetCarrier.From(SampleJson(), Now)!;

        Assert.Equal("My Carrier", carrier.Name);
        Assert.Equal("X9Z-12X", carrier.Callsign);
        Assert.Equal("Colonia", carrier.System);
        Assert.Equal("normalOperation", carrier.State);
        Assert.Equal(650, carrier.Fuel);
        Assert.Equal(1_500_000_000, carrier.Balance);
        Assert.Equal(250_000_000, carrier.Reserved);
        Assert.Equal(1_250_000_000, carrier.Available);
        Assert.Equal(21000, carrier.FreeSpace);
        Assert.Equal(2, carrier.ShipPacks);

        // Lots merged per commodity, most tons first
        Assert.Equal(new[] { ("Tritium", 1500, 75_000_000L), ("Gold", 200, 9_000_000L) },
            carrier.Cargo.Select(c => (c.Name, c.Tons, c.Value)));
        Assert.Equal(1700, carrier.CargoTons);

        Assert.Equal(new CarrierOrder("Gold", true, 200, 9500, 0), carrier.Orders[0]);
        Assert.Equal(new CarrierOrder("Steel", false, 5000, 4500, 1200), carrier.Orders[1]);
    }

    [Fact]
    public void NoCarrier_IsNull() =>
        Assert.Null(FleetCarrier.From(JsonNode.Parse("""{"name":{}}""")!.AsObject(), Now));

    [Theory]
    [InlineData("4D792043617272696572", "My Carrier")]
    [InlineData("Plain Name", "Plain Name")]
    [InlineData("ABC", "ABC")]   // odd length: not hex
    [InlineData("", null)]
    public void VanityName(string value, string? name) => Assert.Equal(name, FleetCarrier.VanityName(value));

    [Fact]
    public void EmptyListsAsCapiSendsThem()
    {
        var carrier = FleetCarrier.From(JsonNode.Parse(
            """{"name":{"callsign":"X9Z-12X"},"cargo":[],"orders":{"commodities":{"sales":[],"purchases":[]}}}""")!.AsObject(), Now)!;

        Assert.Equal("X9Z-12X", carrier.Name);
        Assert.Empty(carrier.Cargo);
        Assert.Empty(carrier.Orders);
    }

    [Fact]
    public async Task CarrierScreen_ReadsTheCarrier_AndKeepsIt()
    {
        using (var service = Service())
        {
            using var stop = new CancellationTokenSource();
            var run = service.StartAsync(stop.Token);

            _host.Lines($$"""{"timestamp":"{{Now:yyyy-MM-ddTHH:mm:ssZ}}","event":"CarrierStats","CarrierID":3700000000,"Callsign":"X9Z-12X"}""");

            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (service.Current is null)
            {
                Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the carrier");
                await Task.Delay(20);
            }
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

            Assert.Equal("X9Z-12X", service.Current.Callsign);
            Assert.StartsWith("Read from Frontier at", service.LastResult);
            Assert.True(File.Exists(Cache));
        }

        // Next start: the saved answer, without asking Frontier
        using var next = Service();
        using var stopNext = new CancellationTokenSource();
        var running = next.StartAsync(stopNext.Token);
        var wait = DateTime.UtcNow.AddSeconds(10);
        while (next.Current is null)
        {
            Assert.True(DateTime.UtcNow < wait, "Timed out loading the saved carrier");
            await Task.Delay(20);
        }
        stopNext.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.Single(_capi.Calls);
        Assert.Equal(1500, next.Current.Cargo[0].Tons);
    }

    [Fact]
    public async Task Refresh_IsLimited()
    {
        using var service = Service();

        await service.RefreshAsync();
        await service.RefreshAsync();
        Assert.Single(_capi.Calls);
        Assert.Contains("can be read again", service.LastResult);

        _time.Now += CarrierDataService.ManualCooldown;
        await service.RefreshAsync();
        Assert.Equal(2, _capi.Calls.Count);
        Assert.All(_capi.Calls, c => Assert.Equal((Galaxy.Live, CapiClient.FleetCarrier), c));
    }

    [Fact]
    public async Task OpeningTheScreenAgain_WaitsLonger()
    {
        using var service = Service();
        await service.RequestAsync(CarrierDataService.AutoCooldown, CancellationToken.None);

        _time.Now += TimeSpan.FromMinutes(5);
        await service.RequestAsync(CarrierDataService.AutoCooldown, CancellationToken.None);
        Assert.Single(_capi.Calls);
    }

    [Fact]
    public async Task SignedOut_AsksNothing()
    {
        _session.IsSignedIn = false;
        using var service = Service();

        await service.RefreshAsync();

        Assert.Empty(_capi.Calls);
        Assert.Contains("Sign in to Frontier", service.LastResult);
    }

    [Fact]
    public async Task CapiFailure_IsReported()
    {
        _capi.Fail(CapiClient.FleetCarrier, new CapiException("Frontier's Companion API answered 500 for /fleetcarrier."));
        using var service = Service();

        await service.RefreshAsync();

        Assert.Null(service.Current);
        Assert.Contains("answered 500", service.LastResult);
    }

    [Fact]
    public async Task NoCarrier_IsSaid()
    {
        _capi.Answer(CapiClient.FleetCarrier, """{"name":{}}""");
        using var service = Service();

        await service.RefreshAsync();

        Assert.Null(service.Current);
        Assert.Contains("no fleet carrier", service.LastResult);
    }
}
