using ED.Assistant.Application.State;
using ED.Assistant.Domain.Carriers;
using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.Helpers.Carriers;
using ED.Assistant.Presentation.Helpers.Overlay;

namespace ED.Assistant.Tests.Carriers;

/// <summary>The fleet carrier from its journal events: stats, jumps, location, tritium and bank.</summary>
public sealed class CarrierTests
{
    private const long Id = 3700000000;
    internal static readonly DateTime Requested = new(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);

    internal const string Stats =
        """{"timestamp":"2026-12-04T17:50:00Z","event":"CarrierStats","CarrierID":3700000000,"CarrierType":"FleetCarrier","Callsign":"X9X-9XX","Name":"NIGHT WATCH","DockingAccess":"all","AllowNotorious":false,"FuelLevel":541,"JumpRangeCurr":500.0,"JumpRangeMax":500.0,"PendingDecommission":false,"SpaceUsage":{"TotalCapacity":25000,"Crew":6170,"Cargo":1201,"CargoSpaceReserved":0,"ShipPacks":0,"ModulePacks":4104,"FreeSpace":13525},"Finance":{"CarrierBalance":2200000000,"ReserveBalance":120000000,"AvailableBalance":2080000000,"ReservePercent":5},"Crew":[],"ShipPacks":[],"ModulePacks":[]}""";

    internal const string Location =
        """{"timestamp":"2026-12-04T17:40:00Z","event":"CarrierLocation","CarrierType":"FleetCarrier","CarrierID":3700000000,"StarSystem":"Sol","SystemAddress":10477373803,"BodyID":0}""";

    internal const string JumpRequest =
        """{"timestamp":"2026-12-04T18:00:00Z","event":"CarrierJumpRequest","CarrierType":"FleetCarrier","CarrierID":3700000000,"SystemName":"Colonia","Body":"Colonia A","SystemAddress":3238296097059,"BodyID":1,"DepartureTime":"2026-12-04T18:15:00Z"}""";

    private const string Cancelled = """{"timestamp":"2026-12-04T18:05:00Z","event":"CarrierJumpCancelled","CarrierID":3700000000}""";

    private const string Fuel = """{"timestamp":"2026-12-04T18:06:00Z","event":"CarrierDepositFuel","CarrierID":3700000000,"Amount":200,"Total":741}""";

    private const string Finance =
        """{"timestamp":"2026-12-04T18:07:00Z","event":"CarrierFinance","CarrierID":3700000000,"TaxRate":0,"CarrierBalance":2300000000,"ReserveBalance":100000000,"AvailableBalance":2200000000,"ReservePercent":4}""";

    private const string Transfer =
        """{"timestamp":"2026-12-04T18:08:00Z","event":"CarrierBankTransfer","CarrierID":3700000000,"Deposit":100000000,"PlayerBalance":5000000,"CarrierBalance":2400000000}""";

    private const string SquadronRequest =
        """{"timestamp":"2026-12-04T18:00:00Z","event":"CarrierJumpRequest","CarrierType":"SquadronCarrier","CarrierID":42,"SystemName":"Lave","SystemAddress":1,"DepartureTime":"2026-12-04T18:15:00Z"}""";

    private static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    [Fact]
    public async Task Stats_DescribeTheCarrier_AndKeepItsLocation()
    {
        var carrier = (await ApplyAsync(Location, Stats)).Carrier!;

        Assert.Equal(Id, carrier.Id);
        Assert.Equal("X9X-9XX", carrier.Callsign);
        Assert.Equal("NIGHT WATCH", carrier.Name);
        Assert.Equal("Sol", carrier.System);
        Assert.Equal(541, carrier.Fuel);
        Assert.Equal(2_200_000_000, carrier.Balance);
        Assert.Equal(13_525, carrier.FreeSpace);
        Assert.Equal(25_000, carrier.Capacity);
    }

    [Fact]
    public async Task JumpRequest_IsPending_UntilItLeaves_ThenItIsTheLocation()
    {
        var carrier = (await ApplyAsync(Location, Stats, JumpRequest)).Carrier!;

        Assert.Equal("Colonia", carrier.PendingJumpAt(Requested.AddMinutes(10))?.System);
        Assert.Equal("Sol", carrier.SystemAt(Requested.AddMinutes(10)));
        Assert.Null(carrier.PendingJumpAt(Requested.AddMinutes(16)));
        Assert.Equal("Colonia", carrier.SystemAt(Requested.AddMinutes(16)));
        Assert.Equal(Requested.AddMinutes(20), carrier.CooldownEndsAt(Requested.AddMinutes(16)));
        Assert.Null(carrier.CooldownEndsAt(Requested.AddMinutes(21)));
    }

    [Fact]
    public async Task Cancelled_ClearsTheJump()
    {
        var carrier = (await ApplyAsync(Location, Stats, JumpRequest, Cancelled)).Carrier!;

        Assert.Null(carrier.Jump);
        Assert.Equal("Sol", carrier.SystemAt(Requested.AddHours(1)));
    }

    [Fact]
    public async Task FuelFinanceAndTransfers_UpdateTheCarrier()
    {
        var carrier = (await ApplyAsync(Stats, Fuel, Finance, Transfer)).Carrier!;

        Assert.Equal(741, carrier.Fuel);
        Assert.Equal(100_000_000, carrier.Reserve);
        Assert.Equal(2_400_000_000, carrier.Balance);
    }

    [Fact]
    public async Task SquadronCarriers_AndOtherIds_AreIgnored()
    {
        var state = await ApplyAsync(SquadronRequest,
            """{"timestamp":"2026-12-04T18:06:00Z","event":"CarrierDepositFuel","CarrierID":42,"Amount":200,"Total":900}""");

        Assert.Null(state.Carrier);
    }

    [Fact]
    public async Task JumpWithoutStats_StillStartsTheCarrier()
    {
        var carrier = (await ApplyAsync(JumpRequest)).Carrier!;

        Assert.Equal(Id, carrier.Id);
        Assert.Null(carrier.Fuel);
        Assert.Equal("Colonia", carrier.Jump?.System);
    }

    [Fact]
    public void NextRequest_AfterAnUnseenDeparture_StartsFromTheDestination()
    {
        var first = new FleetCarrier { Id = Id, System = "Sol" }
            .WithJump(new CarrierJumpRequestEvent { Timestamp = Requested, SystemName = "Colonia", DepartureTime = Requested.AddMinutes(15) });

        var second = first.WithJump(new CarrierJumpRequestEvent { Timestamp = Requested.AddHours(1), SystemName = "Sagittarius A*" });

        Assert.Equal("Colonia", second.System);
        Assert.Equal(Requested.AddMinutes(15), second.LastDeparture);
        // No departure time in old journals: the usual 15 minutes
        Assert.Equal(Requested.AddHours(1).AddMinutes(15), second.Jump?.Departure);
    }

    [Fact]
    public async Task CarrierEvents_DontCrowdTheRecentEvents()
    {
        var state = await ApplyAsync(Location, Stats, JumpRequest, Cancelled, Fuel, Finance, Transfer);

        Assert.Empty(state.RecentEvents);
    }

    [Fact]
    public async Task Display_ShowsTheJumpCountdown()
    {
        var carrier = (await ApplyAsync(Location, Stats, JumpRequest)).Carrier;

        var display = CarrierDisplay.From(carrier, Requested.AddMinutes(3));

        Assert.True(display.HasCarrier);
        Assert.Equal("NIGHT WATCH", display.Title);
        Assert.Equal("X9X-9XX · docking: all", display.Subtitle);
        Assert.Equal("Sol", display.Location);
        Assert.Equal("541 / 1,000 t", display.Fuel);
        Assert.Equal(54.1, display.FuelPercent, 1);
        Assert.Equal("2.2 B", display.Balance);
        Assert.Equal("13,525 t free of 25,000 t", display.Space);
        Assert.Equal(45.9, display.SpaceUsedPercent);
        Assert.Equal("Jumping to Colonia", display.JumpStatus);
        Assert.EndsWith("in 12 m", display.JumpDetails);
        Assert.Equal("Colonia", display.JumpTarget);
        Assert.True(display.HasPendingJump);
    }

    [Fact]
    public async Task Display_AfterTheJump_CoolsDownThenIsReady()
    {
        var carrier = (await ApplyAsync(Location, Stats, JumpRequest)).Carrier;

        var cooling = CarrierDisplay.From(carrier, Requested.AddMinutes(17));
        var ready = CarrierDisplay.From(carrier, Requested.AddMinutes(30));

        Assert.Equal("Cooling down", cooling.JumpStatus);
        Assert.Equal("Colonia", cooling.Location);
        Assert.Equal("Ready to jump", ready.JumpStatus);
        Assert.Equal("Range 500 ly", ready.JumpDetails);
    }

    [Fact]
    public void Display_WithoutACarrier()
    {
        Assert.Same(CarrierDisplay.Empty, CarrierDisplay.From(null, Requested));
        Assert.True(CarrierDisplay.From(new FleetCarrier { Id = 1, Fuel = 100 }, Requested).IsFuelLow);
    }

    [Fact]
    public async Task Overlay_OnlyWhileAJumpIsScheduledOrCooling()
    {
        var carrier = (await ApplyAsync(Location, Stats, JumpRequest)).Carrier;

        var pending = CarrierOverlaySection.Content(carrier, Requested.AddMinutes(3))!;
        var cooling = CarrierOverlaySection.Content(carrier, Requested.AddMinutes(17))!;

        Assert.Equal("CARRIER JUMP", pending.Title);
        Assert.Equal("Colonia", pending.Headline);
        Assert.True(pending.CopyHeadline);
        Assert.Contains("Tritium 541 / 1,000 t", pending.Lines);
        Assert.Equal("Cooling down at Colonia", cooling.Headline);
        Assert.Null(CarrierOverlaySection.Content(carrier, Requested.AddMinutes(30)));
        Assert.Null(CarrierOverlaySection.Content(null, Requested));
    }
}
