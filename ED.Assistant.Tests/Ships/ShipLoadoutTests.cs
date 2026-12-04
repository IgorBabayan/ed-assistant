using System.Text.Json;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Ships;

namespace ED.Assistant.Tests.Ships;

public sealed class ShipLoadoutTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    internal static LoadoutEvent Loadout() => JsonSerializer.Deserialize<LoadoutEvent>(ShipTestLines.Loadout, Options)!;

    [Fact]
    public void From_ReadsTheShip()
    {
        var ship = ShipLoadout.From(Loadout());

        Assert.Equal(12, ship.ShipId);
        Assert.Equal("Krait Mk II", ship.TypeName);
        Assert.Equal("Night Owl", ship.Name);
        Assert.Equal("KR-02T", ship.Ident);
        Assert.Equal(212_400_000, ship.Value);
        Assert.Equal(10_620_000, ship.Rebuy);
        Assert.Equal(31.254, ship.MaxJumpRange, 3);
        Assert.Equal(128, ship.CargoCapacity);
        Assert.Equal(32, ship.FuelMain);
        Assert.Equal(0.83, ship.HullHealth, 2);
    }

    [Fact]
    public void From_SkipsCosmetics_AndOrdersByGroupThenSlot()
    {
        var ship = ShipLoadout.From(Loadout());

        Assert.DoesNotContain(ship.Modules, m => m.Slot is "PaintJob" or "PlanetaryApproachSuite");
        Assert.Equal(
            new[] { "Armour", "PowerPlant", "FrameShiftDrive", "Slot01_Size6", "Slot02_Size6", "Military01",
                "LargeHardpoint1", "MediumHardpoint1", "TinyHardpoint1", "TinyHardpoint2" },
            ship.Modules.Select(m => m.Slot));
    }

    [Fact]
    public void From_NamesTheEngineering()
    {
        var fsd = ShipLoadout.From(Loadout()).Modules.Single(m => m.Slot == "FrameShiftDrive");

        Assert.Equal("Frame Shift Drive", fsd.Name);
        Assert.Equal("5A", fsd.Rating);
        Assert.True(fsd.IsEngineered);
        Assert.Equal(5, fsd.Grade);
        Assert.Equal("Increased range", fsd.Blueprint, ignoreCase: true);
        Assert.Equal("Mass Manager", fsd.Experimental);
        Assert.Equal("Felicity Farseer", fsd.Engineer);
    }

    [Fact]
    public void From_KeepsPowerAndHealth()
    {
        var modules = ShipLoadout.From(Loadout()).Modules;

        Assert.False(modules.Single(m => m.Slot == "Slot02_Size6").IsOn);
        Assert.Equal(0.9, modules.Single(m => m.Slot == "LargeHardpoint1").Health, 2);
        Assert.False(modules.Single(m => m.Slot == "Armour").IsEngineered);
    }

    [Fact]
    public void Export_KeepsTheFieldsTheAppDoesntRead()
    {
        var json = LoadoutExport.Json(Loadout());

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Assert.Equal("Loadout", root.GetProperty("event").GetString());
        Assert.Equal("krait_mkii", root.GetProperty("Ship").GetString());
        var fsd = root.GetProperty("Modules").EnumerateArray().Single(m => m.GetProperty("Slot").GetString() == "FrameShiftDrive");
        var engineering = fsd.GetProperty("Engineering");
        Assert.Equal(128673694, engineering.GetProperty("BlueprintID").GetInt64());
        Assert.Equal(1501.5, engineering.GetProperty("Modifiers")[0].GetProperty("Value").GetDouble());
        // Optional fields the game didn't write aren't invented
        var paint = root.GetProperty("Modules").EnumerateArray().Single(m => m.GetProperty("Slot").GetString() == "PaintJob");
        Assert.False(paint.TryGetProperty("Value", out _));
        Assert.False(paint.TryGetProperty("Engineering", out _));
    }

    [Fact]
    public void PlannerLinks_CarryTheGzippedLoadout()
    {
        var loadout = Loadout();

        var edsy = LoadoutExport.EdsyUrl(loadout);
        var coriolis = LoadoutExport.CoriolisUrl(loadout);

        Assert.StartsWith("https://edsy.org/#/I=", edsy);
        Assert.StartsWith("https://coriolis.io/import?data=", coriolis);
        var data = edsy["https://edsy.org/#/I=".Length..];
        Assert.DoesNotContain("+", data);
        Assert.DoesNotContain("/", data);
        Assert.DoesNotContain("=", data.Replace("%3D", ""));
        Assert.Equal(LoadoutExport.Json(loadout), LoadoutExport.Decode(data));
    }
}
