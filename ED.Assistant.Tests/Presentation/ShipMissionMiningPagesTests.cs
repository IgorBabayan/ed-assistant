using System.Runtime.InteropServices;
using System.Text.Json;
using ED.Assistant.Application.Dialog;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Mining;
using ED.Assistant.Domain.Missions;
using ED.Assistant.Domain.Ships;
using ED.Assistant.Presentation.ViewModels.Mining;
using ED.Assistant.Presentation.ViewModels.Missions;
using ED.Assistant.Presentation.ViewModels.Ships;
using ED.Assistant.Tests.Inventory;
using ED.Assistant.Tests.Mining;
using ED.Assistant.Tests.Missions;
using ED.Assistant.Tests.Ships;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The Ship, Missions and Mining pages show what the journal state holds.</summary>
public sealed class ShipMissionMiningPagesTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private static readonly DateTime Now = MissionLogTests.Now;

    private sealed class RecordingLauncher : IUrlLauncher
    {
        public List<string> Opened { get; } = [];
        public bool Open(string url)
        {
            Opened.Add(url);
            return true;
        }
    }

    private readonly RecordingLauncher _launcher = new();

    private ShipViewModel Ship() => new(new NoopLoader(), PageServices.StateStore(), PageServices.Cache(), _launcher);

    private static ShipFleet Fleet() =>
        ShipFleet.From(JsonSerializer.Deserialize<StoredShipsEvent>(ShipTestLines.StoredShips, Options)!);

    [Fact]
    public void Ship_WithoutLoadout_SaysSo_AndCantOpenThePlanners()
    {
        using var vm = Ship();

        vm.Apply(null, ShipFleet.Empty, Now);

        Assert.False(vm.Display.HasShip);
        Assert.Empty(vm.ModuleGroups);
        Assert.False(vm.OpenEdsyCommand.CanExecute(null));
        Assert.Equal("Open a shipyard in the game to list your stored ships.", vm.FleetSummary);
    }

    [Fact]
    public void Ship_ShowsTilesModulesAndFleet()
    {
        using var vm = Ship();

        vm.Apply(ShipLoadout.From(ShipLoadoutTests.Loadout()), Fleet(), Now);

        Assert.Equal("Night Owl", vm.Display.Title);
        Assert.Equal("Krait Mk II · KR-02T", vm.Display.Subtitle);
        Assert.Equal("212.4 M", vm.Display.Value);
        Assert.Equal("31.25 ly", vm.Display.JumpRange);
        Assert.Equal("83%", vm.Display.Hull);
        Assert.True(vm.Display.IsHullDamaged);
        Assert.Equal("1 of 10 modules engineered", vm.Display.Engineered);
        Assert.Equal(new[] { "Core internals (3)", "Optional internals (3)", "Hardpoints (2)", "Utility mounts (2)" },
            vm.ModuleGroups.Select(g => g.Header));

        // A weapon's mount already says its size; only optional slots show theirs
        Assert.Equal("Fixed · Large", vm.ModuleGroups[2].Modules.Single(m => m.Name == "Multi-Cannon").Details);
        Assert.Equal("Size 6", vm.ModuleGroups[1].Modules.Single(m => m.Name == "Prismatic Shield Generator").Details);
        Assert.Equal("", vm.ModuleGroups[3].Modules.Single(m => m.Name == "Heat Sink Launcher").Details);

        var fsd = vm.ModuleGroups[0].Modules.Single(m => m.Name == "Frame Shift Drive");
        Assert.Equal("Increased range · G5", fsd.Engineering);
        Assert.Equal("G5", fsd.GradeTag);
        Assert.Equal("Mass Manager", fsd.Experimental);

        Assert.True(vm.HasFleet);
        Assert.Equal(2, vm.Fleet.Count);
        Assert.Equal("Wanted", vm.Fleet.Single(f => f.Type == "Anaconda").Status);
        Assert.Equal("2 ships · 418 M", vm.FleetSummary);
    }

    [Fact]
    public void Ship_FleetNeverListsTheShipFlown()
    {
        using var vm = Ship();
        var fleet = Fleet().Store(12, "krait_mkii", 3, null);

        vm.Apply(ShipLoadout.From(ShipLoadoutTests.Loadout()), fleet, Now);

        Assert.DoesNotContain(vm.Fleet, f => f.Type == "Krait Mk II");
    }

    [Fact]
    public void Ship_PlannerButtonsOpenTheLinks()
    {
        using var vm = Ship();
        vm.Apply(ShipLoadout.From(ShipLoadoutTests.Loadout()), ShipFleet.Empty, Now);

        Assert.True(vm.OpenEdsyCommand.CanExecute(null));
        vm.OpenEdsyCommand.Execute(null);
        vm.OpenCoriolisCommand.Execute(null);

        Assert.Equal(2, _launcher.Opened.Count);
        Assert.StartsWith("https://edsy.org/#/I=", _launcher.Opened[0]);
        Assert.StartsWith("https://coriolis.io/import?data=", _launcher.Opened[1]);
    }

    [Fact]
    public void Missions_ShowRowsAndTiles()
    {
        using var vm = new MissionsViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());
        var log = MissionLog.Empty
            .Accept(JsonSerializer.Deserialize<MissionAcceptedEvent>(MissionLogTests.Accepted(1, "2026-01-01T10:40:00Z"), Options)!)
            .Accept(JsonSerializer.Deserialize<MissionAcceptedEvent>(MissionLogTests.Accepted(2, "2026-01-02T10:00:00Z", reward: 800_000), Options)!)
            .End(JsonSerializer.Deserialize<MissionEndedEvent>(MissionLogTests.Ended("MissionCompleted", 5, 3_000_000), Options)!);

        vm.Apply(log, Now);

        Assert.False(vm.HasNoMissions);
        Assert.Equal(2, vm.Missions.Count);
        Assert.Equal("2 / 20", vm.ActiveText);
        Assert.Equal("2 M", vm.RewardText);
        Assert.Equal("40 m", vm.NextExpiryText);
        Assert.True(vm.IsNextExpiryUrgent);
        Assert.Equal("1 · 3 M", vm.CompletedText);
    }

    [Fact]
    public void Missions_Empty()
    {
        using var vm = new MissionsViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());

        vm.Apply(MissionLog.Empty, Now);

        Assert.True(vm.HasNoMissions);
        Assert.Equal("—", vm.NextExpiryText);
        Assert.Equal("0", vm.CompletedText);
    }

    [Fact]
    public void Mining_ShowsTheSession()
    {
        using var vm = new MiningViewModel(new NoopLoader(), PageServices.StateStore(), PageServices.Cache());
        var stats = MiningStats.Empty
            .WithLimpets(8)
            .WithProspect(MiningStatsTests.Read(MiningStatsTests.Motherlode))
            .WithRefined(MiningStatsTests.Start.AddMinutes(1), "Painite");

        vm.Apply(stats, MiningStatsTests.Start.AddMinutes(2));

        Assert.True(vm.Display.HasActivity);
        Assert.Equal("Motherlode: Alexandrite", vm.Display.LastProspectHeadline);
        Assert.Equal("1 t", vm.Display.Refined);
        Assert.Equal("8", vm.Display.Limpets);
    }

    [Fact]
    public void UrlLauncher_PassesTheUrlAsOneArgument()
    {
        const string url = "https://edsy.org/#/I=abc%3D";

        var windows = UrlLauncher.StartInfo(url, OSPlatform.Windows);
        var linux = UrlLauncher.StartInfo(url, OSPlatform.Linux);
        var mac = UrlLauncher.StartInfo(url, OSPlatform.OSX);

        Assert.True(windows.UseShellExecute);
        Assert.Equal(url, windows.FileName);
        Assert.Equal("xdg-open", linux.FileName);
        Assert.Equal(new[] { url }, linux.ArgumentList);
        Assert.Equal("open", mac.FileName);
        Assert.False(new UrlLauncher().Open("file:///etc/passwd"));
    }
}
