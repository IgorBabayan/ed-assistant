using System.Globalization;
using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.Helpers.Dashboard;
using ED.Assistant.Presentation.ViewModels.Dashboard;

namespace ED.Assistant.Tests.Dashboard;

public class RecentEventsBuilderTests
{
    private static readonly DateTime Utc = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private static IReadOnlyList<string> Messages(params IJournalEvent[] events)
        => RecentEventsBuilder.Build(events, 50, Utc.ToLocalTime()).Select(e => e.Message).ToList();

    [Fact]
    public void Build_FormatsKnownEvents()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var messages = Messages(
                new FSDJumpEvent { Timestamp = Utc, StarSystem = "Sol", JumpDist = 12.5 },
                new LocationEvent { Timestamp = Utc, Event = "Location", StarSystem = "Sol" },
                new LocationEvent { Timestamp = Utc, Event = "CarrierJump", StarSystem = "Achenar" },
                new LoadGameEvent { Timestamp = Utc, Ship = "Anaconda", ShipName = "Endeavour", ShipIdent = "ED-01" },
                new ScanEvent
                {
                    Timestamp = Utc, BodyName = "Sol 3", PlanetClass = "Earthlike body",
                    TerraformState = "Terraformable", IsLandable = true, WasDiscovered = false
                },
                new ScanEvent { Timestamp = Utc, BodyName = "Sol", StarType = "G", WasDiscovered = true });

            // Newest first
            Assert.Equal(new[]
            {
                "Scanned Sol: G-class star",
                "Scanned Sol 3: Earthlike body, terraformable, landable, first discovery",
                "Game loaded in Anaconda Endeavour (ED-01)",
                "Carrier jumped to Achenar",
                "Located in Sol",
                "Jumped to Sol (12.50 ly)"
            }, messages);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Build_FormatsSignalsAndOrganics()
    {
        var messages = Messages(
            new FSSBodySignalsEvent
            {
                Timestamp = Utc, BodyName = "B 1",
                Signals = [new SignalItem { TypeId = "$SAA_SignalType_Biological;", Name = "Biological", Count = 2 }]
            },
            new SAASignalsFoundEvent { Timestamp = Utc, BodyName = "B 2", Signals = [] },
            new ScanOrganicEvent { Timestamp = Utc, ScanType = "Sample", Species = "Bacterium Aurasus" },
            new ScanOrganicEvent { Timestamp = Utc, ScanType = "Odd", GenusId = "$Codex_Ent_Bacterial_Genus_Name;" });

        Assert.Equal(new[]
        {
            "Scanned (Odd) Codex Ent Bacterial Genus Name",
            "Sampled Bacterium Aurasus",
            "Surface mapped: B 2",
            "Signals detected on B 1: 2 Biological"
        }, messages);
    }

    [Fact]
    public void Build_SkipsEventsWithoutMessage_AndRespectsLimit()
    {
        var events = new IJournalEvent[]
        {
            new LocationEvent { Timestamp = Utc, StarSystem = "A" },
            new CommanderEvent { Timestamp = Utc },
            new ScanEvent { Timestamp = Utc, BodyName = "A Belt Cluster 1" },
            new LocationEvent { Timestamp = Utc, StarSystem = "B" },
            new LocationEvent { Timestamp = Utc, StarSystem = "C" }
        };

        var result = RecentEventsBuilder.Build(events, 2, Utc.ToLocalTime());

        Assert.Equal(new[] { "Located in C", "Located in B" }, result.Select(r => r.Message));
        Assert.Empty(RecentEventsBuilder.Build(events, 0, Utc.ToLocalTime()));
    }

    [Fact]
    public void Build_ShowsRelativeTime_AndDateForOlderEvents()
    {
        var local = Utc.ToLocalTime();
        var older = Utc.AddDays(-3);

        var result = RecentEventsBuilder.Build(
            [
                new LocationEvent { Timestamp = older, StarSystem = "Old" },
                new LocationEvent { Timestamp = Utc.AddMinutes(-2), StarSystem = "Recent" },
                new LocationEvent { Timestamp = Utc, StarSystem = "Now" }
            ],
            10, local);

        Assert.Equal(new[] { "just now", "2 min ago", older.ToLocalTime().ToString("dd.MM HH:mm", CultureInfo.InvariantCulture) },
            result.Select(r => r.Ago));
        Assert.False(string.IsNullOrEmpty(result[2].FullTime));
    }

    [Fact]
    public void Build_GivesEveryEventATitleAndIcon()
    {
        var result = RecentEventsBuilder.Build(
            [
                new FSDJumpEvent { Timestamp = Utc, StarSystem = "Sol" },
                new LocationEvent { Timestamp = Utc, Event = "CarrierJump", StarSystem = "Achenar" },
                new LocationEvent { Timestamp = Utc, Event = "Location", StarSystem = "Sol" },
                new LoadGameEvent { Timestamp = Utc, Ship = "Anaconda" },
                new ScanEvent { Timestamp = Utc, BodyName = "Sol", StarType = "G" },
                new FSSBodySignalsEvent { Timestamp = Utc, BodyName = "B 1", Signals = [] },
                new SAASignalsFoundEvent { Timestamp = Utc, BodyName = "B 2", Signals = [] },
                new ScanOrganicEvent { Timestamp = Utc, ScanType = "Log", Species = "Bacterium Aurasus" }
            ],
            50, Utc.ToLocalTime());

        // Newest first
        Assert.Equal(new[]
        {
            ("Organic Scan", RecentEventKind.Organic),
            ("Surface Mapped", RecentEventKind.Signals),
            ("Signals Detected", RecentEventKind.Signals),
            ("Body Scanned", RecentEventKind.Scan),
            ("Game Loaded", RecentEventKind.Game),
            ("Location", RecentEventKind.System),
            ("Carrier Jump", RecentEventKind.System),
            ("System Entered", RecentEventKind.System)
        }, result.Select(r => (r.Title, r.Kind)));

        Assert.Equal(DashboardIcons.Organic, result[0].IconPath);
        Assert.Equal(DashboardIcons.Signals, result[1].IconPath);
        Assert.Equal(DashboardIcons.Scan, result[3].IconPath);
        Assert.Equal(DashboardIcons.Ship, result[4].IconPath);
        Assert.Equal(DashboardIcons.Location, result[7].IconPath);
    }
}
