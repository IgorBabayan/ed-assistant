using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Frontier;
using ED.Assistant.Plugins.MarketConnector.Services;
using ED.Assistant.Plugins.MarketConnector.Settings;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>EDMC's core loop: dock, read the station from Frontier, send it to EDDN.</summary>
public sealed class StationDataServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);

    private readonly FakeJournalHost _host = new();
    private readonly ManualTime _time = new(Now);
    private readonly FakeSession _session = new();
    private readonly FakeCapi _capi = new FakeCapi()
        .Answer(CapiClient.Profile, CapiSamples.Profile())
        .Answer(CapiClient.Market, CapiSamples.Market)
        .Answer(CapiClient.Shipyard, CapiSamples.Shipyard);
    private readonly RecordingEddn _eddn = new();
    private readonly MemorySettings<EddnSettings> _settings = new(new EddnSettings());
    private readonly StationDataService _service;

    public StationDataServiceTests()
    {
        _service = new StationDataService(_host, _session, _capi, _eddn, _settings, _time, TimeSpan.Zero, "0.2.0");
    }

    public void Dispose() => _service.Dispose();

    private static string Fileheader(string version = "4.2.0.100") =>
        $$"""{"timestamp":"2026-12-04T13:50:00Z","event":"Fileheader","part":1,"gameversion":"{{version}}","build":"r1 "}""";

    private static string LoadGame(string commander = "Jameson", string extra = "\"Horizons\":true,\"Odyssey\":true,\"gameversion\":\"4.2.0.100\"") =>
        $$"""{"timestamp":"2026-12-04T13:51:00Z","event":"LoadGame","Commander":"{{commander}}",{{extra}}}""";

    private static string Docked(string services = "\"dock\",\"commodities\",\"outfitting\",\"shipyard\"", DateTimeOffset? at = null, long marketId = CapiSamples.MarketId) =>
        $$"""
        {"timestamp":"{{(at ?? Now).UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}}","event":"Docked","StationName":"Jameson Memorial","StationType":"Orbis",
         "StarSystem":"Shinrarta Dezhra","SystemAddress":3932277478106,"MarketID":{{marketId}},"StationServices":[{{services}}]}
        """;

    /// <summary>Feeds the lines and runs the dockings they queued.</summary>
    private async Task Play(params string[] lines)
    {
        _host.Lines(lines);
        using var stop = new CancellationTokenSource();
        var run = _service.StartAsync(stop.Token);
        // The loop handles what is queued, then waits: stop it once the queue is empty
        await Task.Delay(50);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task Docking_SendsMarketOutfittingAndShipyard_FromCapi()
    {
        await Play(Fileheader(), LoadGame(), Docked());

        Assert.Equal(3, _eddn.Sent.Count);
        var market = _eddn.Schema(EddnMessages.CommoditySchema);
        Assert.Equal("Jameson", (string?)market["header"]!["uploaderID"]);
        Assert.Equal("Shinrarta Dezhra", (string?)market["message"]!["systemName"]);
        Assert.True((bool?)market["message"]!["odyssey"]);
        _eddn.Schema(EddnMessages.OutfittingSchema);
        _eddn.Schema(EddnMessages.ShipyardSchema);

        Assert.Equal("Jameson", _session.Commander); // read once from /profile, then kept
        Assert.All(_capi.Calls, c => Assert.Equal(Galaxy.Live, c.Galaxy));
        Assert.StartsWith("Sent market, outfitting, shipyard of Jameson Memorial to EDDN", _service.LastResult);
    }

    [Fact]
    public async Task KnownCommander_SkipsTheProfile()
    {
        _session.SetCommander("Jameson");

        await Play(LoadGame(), Docked());

        Assert.DoesNotContain(_capi.Calls, c => c.Endpoint == CapiClient.Profile);
        Assert.Equal(3, _eddn.Sent.Count);
    }

    [Fact]
    public async Task StationWithoutShipyard_OnlyReadsTheMarket()
    {
        await Play(LoadGame(), Docked("\"dock\",\"commodities\""));

        Assert.DoesNotContain(_capi.Calls, c => c.Endpoint == CapiClient.Shipyard);
        Assert.Single(_eddn.Sent);
    }

    [Fact]
    public async Task StationWithoutMarketOrShipyard_AsksNothing()
    {
        await Play(LoadGame(), Docked("\"dock\",\"refuel\""));

        Assert.Empty(_capi.Calls);
        Assert.Empty(_eddn.Sent);
    }

    [Fact]
    public async Task CapiStillOnThePreviousStation_IsAskedAgain()
    {
        _capi.Answer(CapiClient.Market, CapiSamples.PreviousMarket, CapiSamples.Market);

        await Play(LoadGame(), Docked("\"commodities\""));

        Assert.Equal(2, _capi.Calls.Count(c => c.Endpoint == CapiClient.Market));
        Assert.Single(_eddn.Sent);
    }

    [Fact]
    public async Task CapiNeverReachingTheStation_SendsNothing()
    {
        _capi.Answer(CapiClient.Market, CapiSamples.PreviousMarket);

        await Play(LoadGame(), Docked("\"commodities\""));

        Assert.Equal(StationDataService.StationAttempts, _capi.Calls.Count(c => c.Endpoint == CapiClient.Market));
        Assert.Empty(_eddn.Sent);
        Assert.StartsWith("Frontier had no station data for Jameson Memorial", _service.LastResult);
    }

    [Fact]
    public async Task AnotherCommandersAccount_IsNotSent()
    {
        await Play(LoadGame(commander: "Someone Else"), Docked());

        Assert.Empty(_eddn.Sent);
        Assert.Equal("Signed in to Frontier as CMDR Jameson but playing CMDR Someone Else: station data not sent.", _service.LastResult);
    }

    [Fact]
    public async Task SignedOut_AsksNothing_AndSaysHowToSignIn()
    {
        _session.IsSignedIn = false;

        await Play(LoadGame(), Docked());

        Assert.Empty(_capi.Calls);
        Assert.Contains("sign in to Frontier", _service.LastResult);
    }

    [Fact]
    public async Task StationDataTurnedOff_AsksNothing()
    {
        await _settings.SaveAsync(new EddnSettings { SendStationData = false });

        await Play(LoadGame(), Docked());

        Assert.Empty(_capi.Calls);
        Assert.Null(_service.LastResult);
    }

    [Fact]
    public async Task OldDockedLines_AreTheJournalCatchingUp()
    {
        await Play(LoadGame(), Docked(at: Now - StationDataService.MaxEventAge - TimeSpan.FromSeconds(1)));

        Assert.Empty(_capi.Calls);
    }

    [Fact]
    public async Task Beta_IsNeverSent()
    {
        await Play(Fileheader("4.2.0.100 Beta"), LoadGame(extra: "\"Odyssey\":true"), Docked());

        Assert.Empty(_capi.Calls);
    }

    [Fact]
    public async Task Horizons38Client_ReadsTheLegacyGalaxy_AndOmitsOdyssey()
    {
        await Play(Fileheader("3.8.0.407"), LoadGame(extra: "\"Horizons\":true"), Docked("\"commodities\""));

        Assert.All(_capi.Calls, c => Assert.Equal(Galaxy.Legacy, c.Galaxy));
        var market = _eddn.Schema(EddnMessages.CommoditySchema);
        Assert.Equal("CAPI-Legacy-market", (string?)market["header"]!["gameversion"]);
        Assert.False(market["message"]!.AsObject().ContainsKey("odyssey"));
    }

    [Fact]
    public async Task RedockingAtTheSameMarket_WithinTheCooldown_IsNotSentTwice()
    {
        await Play(LoadGame(), Docked("\"commodities\""), Docked("\"commodities\""));
        Assert.Single(_eddn.Sent);

        _time.Now += StationDataService.SameMarketCooldown;
        await Play(Docked("\"commodities\"", at: _time.Now));

        Assert.Equal(2, _eddn.Sent.Count);
    }

    [Fact]
    public async Task FrontierErrors_AreShown_AndTheLoopGoesOn()
    {
        _capi.Fail(CapiClient.Profile, new CapiException("Frontier's Companion API answered 503 for /profile."));
        await Play(LoadGame(), Docked());
        Assert.Contains("answered 503", _service.LastResult);

        _capi.Answer(CapiClient.Profile, CapiSamples.Profile());
        _time.Now += StationDataService.SameMarketCooldown;
        await Play(Docked(at: _time.Now));

        Assert.Equal(3, _eddn.Sent.Count);
    }

    [Fact]
    public async Task EddnOutage_IsReported()
    {
        var eddn = new RecordingEddn(EddnResult.Failed);
        using var service = new StationDataService(_host, _session, _capi, eddn, _settings, _time, TimeSpan.Zero, "0.2.0");
        _service.Dispose();

        _host.Lines(LoadGame(), Docked("\"commodities\""));
        using var stop = new CancellationTokenSource(200);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.StartAsync(stop.Token));

        Assert.StartsWith("Station data of Jameson Memorial couldn't be sent to EDDN", service.LastResult);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        Assert.Equal(1, _host.LineListeners);

        _service.Dispose();

        Assert.Equal(0, _host.LineListeners);
    }

    [Fact]
    public async Task EddnDown_StationDataGoesToTheOutbox()
    {
        var outbox = new RecordingOutbox();
        using var service = new StationDataService(_host, _session, _capi, new RecordingEddn(EddnResult.Failed), _settings,
            _time, TimeSpan.Zero, "0.5.0", outbox);
        _service.Dispose(); // only the service with the outbox listens

        _host.Lines(Fileheader(), LoadGame(), Docked());
        using var stop = new CancellationTokenSource();
        var run = service.StartAsync(stop.Token);
        await Task.Delay(50);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        Assert.Equal(3, outbox.Messages.Count);
        Assert.All(outbox.Messages, m => Assert.True(EddnOutbox.IsStation(m)));
        Assert.StartsWith("EDDN couldn't be reached: station data of Jameson Memorial will be sent later", service.LastResult);
    }
}
