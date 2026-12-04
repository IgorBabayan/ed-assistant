using System.Text.Json;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Ships;

namespace ED.Assistant.Tests.Ships;

public sealed class ShipFleetTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private static T Read<T>(string line) => JsonSerializer.Deserialize<T>(line, Options)!;

    private static ShipFleet Fleet() => ShipFleet.From(Read<StoredShipsEvent>(ShipTestLines.StoredShips));

    [Fact]
    public void Empty_IsNotKnown()
    {
        Assert.False(ShipFleet.Empty.IsKnown);
        Assert.Empty(ShipFleet.Empty.Ships);
    }

    [Fact]
    public void From_PlacesShipsHereAtTheShipyard_AndRemoteOnesWhereTheyAre()
    {
        var fleet = Fleet();

        Assert.True(fleet.IsKnown);
        Assert.Equal("Shinrarta Dezhra", fleet.ShipyardSystem);
        var asp = fleet.Ships.Single(s => s.ShipId == 3);
        Assert.Equal("Asp Explorer", asp.TypeName);
        Assert.Equal("Long Way", asp.Name);
        Assert.Equal("Shinrarta Dezhra", asp.System);
        Assert.Equal("Jameson Memorial", asp.Station);
        var anaconda = fleet.Ships.Single(s => s.ShipId == 7);
        Assert.Equal("Sol", anaconda.System);
        Assert.Null(anaconda.Station);
        Assert.True(anaconda.Hot);
        Assert.Equal(400_000_000, anaconda.Value);
    }

    [Fact]
    public void Swap_TakesTheShipOut_AndLeavesTheOldOneAtTheShipyard()
    {
        var current = ShipLoadout.From(ShipLoadoutTests.Loadout());
        var swap = Read<ShipyardEvent>(ShipTestLines.SwapToAsp);

        var fleet = Fleet().Store(swap.StoreShipId, swap.StoreOldShip, swap.ShipId, current);

        Assert.DoesNotContain(fleet.Ships, s => s.ShipId == 3);
        var krait = fleet.Ships.Single(s => s.ShipId == 12);
        Assert.Equal("Krait Mk II", krait.TypeName);
        Assert.Equal("Night Owl", krait.Name);
        Assert.Equal(212_400_000, krait.Value);
        Assert.Equal("Jameson Memorial", krait.Station);
    }

    [Fact]
    public void Store_WithoutTheOldLoadout_StillListsTheShip()
    {
        var fleet = Fleet().Store(12, "krait_mkii", null, null);

        var krait = fleet.Ships.Single(s => s.ShipId == 12);
        Assert.Equal("", krait.Name);
        Assert.Equal(0, krait.Value);
        Assert.Equal(3, fleet.Ships.Count);
    }

    [Fact]
    public void Remove_DropsASoldShip_AndIgnoresUnknownIds()
    {
        var fleet = Fleet();

        Assert.DoesNotContain(fleet.Remove(7).Ships, s => s.ShipId == 7);
        Assert.Same(fleet, fleet.Remove(99));
        Assert.Same(fleet, fleet.Remove(null));
    }

    [Fact]
    public void Transfer_MovesTheShipToTheShipyard_InTransitUntilItArrives()
    {
        var transfer = Read<ShipyardEvent>(ShipTestLines.TransferAnaconda);

        var anaconda = Fleet().Transfer(transfer.ShipId, transfer.Timestamp, transfer.TransferTime).Ships.Single(s => s.ShipId == 7);

        Assert.Equal("Shinrarta Dezhra", anaconda.System);
        Assert.Equal(transfer.Timestamp.AddHours(1), anaconda.ArrivesAt);
        Assert.True(anaconda.IsInTransit(transfer.Timestamp.AddMinutes(59)));
        Assert.False(anaconda.IsInTransit(transfer.Timestamp.AddMinutes(61)));
    }

    [Fact]
    public void SellOnRebuy_ReadsItsOwnSpellingOfTheShipId()
    {
        var sale = Read<ShipyardEvent>(ShipTestLines.SellOnRebuy);

        Assert.Equal(3, sale.SellShipId);
    }

    [Fact]
    public void Ships_AreSortedBySystemThenType()
    {
        var fleet = Fleet();

        Assert.Equal(new long[] { 3, 7 }, fleet.Ships.Select(s => s.ShipId));
    }
}
