using ED.Assistant.Application.State;
using ED.Assistant.Domain.Colonisation;
using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.Helpers.Colonisation;
using ED.Assistant.Presentation.Helpers.Overlay;

namespace ED.Assistant.Tests.Colonisation;

/// <summary>Construction sites from the depot, deliveries and claims, through the state applier.</summary>
public sealed class ColonisationTests
{
    internal const long Site = 3956710145;

    internal const string Docked =
        """{"timestamp":"2026-12-04T18:00:00Z","event":"Docked","StationName":"$EXT_PANEL_ColonisationShip; Ardent Hub","StationName_Localised":"System Colonisation Ship: Ardent Hub","StationType":"SurfaceStation","StarSystem":"Col 285 Sector AB-C d1","SystemAddress":1,"MarketID":3956710145}""";

    internal const string Depot =
        """{"timestamp":"2026-12-04T18:00:05Z","event":"ColonisationConstructionDepot","MarketID":3956710145,"ConstructionProgress":0.25,"ConstructionComplete":false,"ConstructionFailed":false,"ResourcesRequired":[{"Name":"$aluminium_name;","Name_Localised":"Aluminium","RequiredAmount":500,"ProvidedAmount":100,"Payment":3239},{"Name":"$steel_name;","Name_Localised":"Steel","RequiredAmount":300,"ProvidedAmount":300,"Payment":5057},{"Name":"$water_name;","Name_Localised":"Water","RequiredAmount":200,"ProvidedAmount":0,"Payment":662}]}""";

    internal const string Delivered =
        """{"timestamp":"2026-12-04T18:10:00Z","event":"ColonisationContribution","MarketID":3956710145,"Contributions":[{"Name":"$Aluminium_name;","Name_Localised":"Aluminium","Amount":150},{"Name":"$Water_name;","Name_Localised":"Water","Amount":20}]}""";

    private const string Claim =
        """{"timestamp":"2026-12-04T17:00:00Z","event":"ColonisationSystemClaim","StarSystem":"Col 285 Sector AB-C d1","SystemAddress":1}""";

    private const string Release =
        """{"timestamp":"2026-12-04T19:00:00Z","event":"ColonisationSystemClaimRelease","StarSystem":"Col 285 Sector AB-C d1","SystemAddress":1}""";

    internal static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    [Fact]
    public async Task Depot_IsNamedByTheStationDockedAt()
    {
        var project = (await ApplyAsync(Docked, Depot)).Colonisation.Current!;

        Assert.Equal(Site, project.MarketId);
        Assert.Equal("System Colonisation Ship: Ardent Hub", project.Name);
        Assert.Equal("Col 285 Sector AB-C d1", project.System);
        Assert.Equal(0.25, project.Progress);
        Assert.Equal(1000, project.RequiredTons);
        Assert.Equal(600, project.RemainingTons);
        Assert.Equal(400 * 3239 + 200 * 662, project.RemainingPayment);
    }

    [Fact]
    public async Task Resources_MostNeededFirst_DeliveredLast()
    {
        var project = (await ApplyAsync(Docked, Depot)).Colonisation.Current!;

        Assert.Equal(new[] { "Aluminium", "Water", "Steel" }, project.Resources.Select(r => r.Name));
        Assert.True(project.Resources[^1].IsDone);
    }

    [Fact]
    public async Task Deliveries_CountAtOnce_WhateverTheNameCase()
    {
        var project = (await ApplyAsync(Docked, Depot, Delivered)).Colonisation.Current!;

        Assert.Equal(250, project.Resources.Single(r => r.Name == "Aluminium").Provided);
        Assert.Equal(20, project.Resources.Single(r => r.Name == "Water").Provided);
        Assert.Equal(430, project.RemainingTons);
        Assert.Equal(0.57, project.Progress, 2);
        Assert.Equal(new DateTime(2026, 12, 4, 18, 10, 0, DateTimeKind.Utc), project.Updated);
    }

    [Fact]
    public async Task DeliveryToAnUnknownSite_ChangesNothing()
    {
        var state = await ApplyAsync(Delivered);

        Assert.Same(ColonisationLog.Empty, state.Colonisation);
    }

    [Fact]
    public async Task DepotWithoutDocking_IsStillTracked()
    {
        var project = Assert.Single((await ApplyAsync(Depot)).Colonisation.Projects);

        Assert.Equal("Construction site", project.Name);
        Assert.Equal("", project.System);
    }

    [Fact]
    public async Task CompletedSite_IsNoLongerCurrent()
    {
        var complete = Depot.Replace("\"ConstructionComplete\":false", "\"ConstructionComplete\":true");

        var log = (await ApplyAsync(Docked, complete)).Colonisation;

        Assert.Null(log.Current);
        Assert.True(Assert.Single(log.Projects).IsComplete);
    }

    [Fact]
    public async Task Claims_AreKept_UntilReleased()
    {
        Assert.Equal(new[] { "Col 285 Sector AB-C d1" }, (await ApplyAsync(Claim, Claim)).Colonisation.Claims);
        Assert.Empty((await ApplyAsync(Claim, Release)).Colonisation.Claims);
    }

    [Fact]
    public async Task Events_DontCrowdTheRecentEvents_AndSnapshotsShareTheLog()
    {
        var state = await ApplyAsync(Claim, Docked, Depot, Delivered);

        Assert.Empty(state.RecentEvents);
        Assert.Same(state.Colonisation, state.CreateSnapshot().Colonisation);
    }

    [Theory]
    [InlineData(720, 1)]
    [InlineData(256, 3)]
    [InlineData(0, null)]
    public async Task TripsLeft_AtTheShipsCapacity(int capacity, int? trips)
    {
        var project = (await ApplyAsync(Docked, Depot)).Colonisation.Current!;

        Assert.Equal(trips, project.TripsLeft(capacity));
    }

    [Fact]
    public async Task Detail_ShowsTheSite()
    {
        var project = (await ApplyAsync(Docked, Depot)).Colonisation.Current;

        var detail = ProjectDetail.From(project, 256);

        Assert.True(detail.HasProject);
        Assert.Equal("Col 285 Sector AB-C d1", detail.System);
        Assert.Equal("25%", detail.Progress);
        Assert.Equal("600 t", detail.Remaining);
        Assert.Equal("3 trips of 256 t", detail.Trips);
        Assert.Equal("1.43 M", detail.Payment);
        var aluminium = detail.Resources[0];
        Assert.Equal("100 / 500 t", aluminium.Delivered);
        Assert.Equal("400 t", aluminium.Remaining);
        Assert.Equal(20, aluminium.Percent);
        Assert.Equal("3,239 cr/t", aluminium.Payment);
        Assert.Equal("Done", detail.Resources[^1].Remaining);
    }

    [Fact]
    public async Task Rows_AndClaims()
    {
        var log = (await ApplyAsync(Claim, Docked, Depot)).Colonisation;

        var row = Assert.Single(ColonisationDisplay.Rows(log));
        Assert.Equal("25%", row.Status);
        Assert.Equal("600 t left", row.Remaining);
        Assert.Equal("Claimed: Col 285 Sector AB-C d1", ColonisationDisplay.Claims(log));
        Assert.Equal("", ColonisationDisplay.Claims(ColonisationLog.Empty));
    }

    [Fact]
    public async Task Overlay_ShowsTheCurrentSite()
    {
        var log = (await ApplyAsync(Docked, Depot)).Colonisation;

        var content = ColonisationOverlaySection.Content(log, 720)!;

        Assert.Equal("CONSTRUCTION", content.Title);
        Assert.Equal("Col 285 Sector AB-C d1", content.Headline);
        Assert.True(content.CopyHeadline);
        Assert.Equal(new[] { "25% · 600 t left · 1 trip of 720 t", "Aluminium 400 t", "Water 200 t" }, content.Lines);
        Assert.Null(ColonisationOverlaySection.Content(ColonisationLog.Empty, 720));
    }
}
