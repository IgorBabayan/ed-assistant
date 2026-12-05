using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.Session;
using ED.Assistant.Presentation.Helpers.History;

namespace ED.Assistant.Tests.History;

public sealed class SessionHistoryDisplayTests
{
    private static readonly DateTime Login = SessionHistoryTests.Login;

    private static SessionStats Session(int day, double hours, long exploration = 0, long organic = 0, long missions = 0,
        long combat = 0, long trade = 0, bool ended = true) =>
        new(Login.AddDays(day), ended ? Login.AddDays(day).AddHours(hours) : null)
        {
            ExplorationEarnings = exploration,
            OrganicEarnings = organic,
            MissionEarnings = missions,
            CombatEarnings = combat,
            TradeEarnings = trade
        };

    [Fact]
    public void Empty_WithoutSessions()
    {
        var display = SessionHistoryDisplay.From([], null, Login);

        Assert.Same(SessionHistoryDisplay.Empty, display);
        Assert.False(display.HasSessions);
    }

    [Fact]
    public void Totals_RatesAndTheBestSession()
    {
        // 2 h for 200 M (100 M/h), 1 h for 300 M (300 M/h)
        var history = new[] { Session(1, 1, combat: 300_000_000), Session(0, 2, exploration: 150_000_000, organic: 50_000_000) };

        var display = SessionHistoryDisplay.From(history, null, Login.AddDays(5));

        Assert.Equal("2", display.Count);
        Assert.Equal("3 h 0 m", display.TimePlayed);
        Assert.Equal("500 M", display.Earned);
        Assert.Equal("166.67 M/h", display.AverageRate);
        Assert.StartsWith("300 M/h · ", display.BestRate);

        Assert.Equal(100, display.Rows[0].RateShare);
        Assert.Equal(33.3, display.Rows[1].RateShare);
        Assert.Equal("100 M/h", display.Rows[1].Rate);
        Assert.Equal("150 M", display.Rows[1].Exploration);
        Assert.Equal("—", display.Rows[1].Missions);
    }

    [Fact]
    public void Activities_MostFirst_WithTheirShare()
    {
        var display = SessionHistoryDisplay.From([Session(0, 2, exploration: 100, organic: 300, missions: 100)], null, Login);

        Assert.Equal(new[] { "Exobiology", "Exploration", "Missions" }, display.Activities.Select(a => a.Name));
        Assert.Equal(60, display.Activities[0].Share);
        Assert.Equal("60%", display.Activities[0].ShareText);
    }

    [Fact]
    public void CurrentSession_IsShownFirst_AsNow()
    {
        var current = Session(3, 0, exploration: 10_000_000, ended: false);

        var display = SessionHistoryDisplay.From([Session(0, 2, exploration: 100)], current, Login.AddDays(3).AddHours(1));

        Assert.Equal(2, display.Rows.Count);
        Assert.True(display.Rows[0].IsCurrent);
        Assert.Equal("Now", display.Rows[0].When);
        Assert.Equal("1 h 0 m", display.Rows[0].Duration);
    }

    [Fact]
    public void EndedCurrentSession_AlreadyInTheHistory_IsNotShownTwice()
    {
        var ended = Session(0, 2, exploration: 100);

        var display = SessionHistoryDisplay.From([ended], ended, Login.AddDays(1));

        Assert.Single(display.Rows);
        Assert.False(display.Rows[0].IsCurrent);
    }

    private static ExplorationLedger Carried(params (DateTime At, long System, int Body)[] bodies)
    {
        var ledger = ExplorationLedger.Empty;
        foreach (var (at, system, body) in bodies)
            ledger = ledger.Scanned(new ScanEvent
            {
                Timestamp = at, SystemAddress = system, BodyId = body, StarSystem = "A",
                PlanetClass = "High metal content body", MassEM = 1.0
            });
        return ledger;
    }

    private static long BodyValue => BodyValues.Estimate(new ScanEvent { PlanetClass = "High metal content body", MassEM = 1.0 })!.Value.ScanValue;

    [Fact]
    public void UnsoldData_CountsForTheSessionThatGatheredIt_BeforeItsSold()
    {
        var current = Session(3, 0, ended: false) with { BodiesScanned = 2, BodiesMapped = 1, SpeciesAnalysed = 1 };
        var history = new[] { Session(0, 2) };
        var carried = Carried((Login.AddDays(3).AddMinutes(5), 1, 1), (Login.AddDays(3).AddMinutes(6), 1, 2),
            (Login.AddMinutes(30), 2, 1));
        // 10 M sampled in the current session, 4 M in the one before
        decimal CollectedSince(DateTime start) => start <= Login ? 14_000_000m : start <= Login.AddDays(3) ? 10_000_000m : 0m;

        var display = SessionHistoryDisplay.From(history, current, Login.AddDays(3).AddHours(1), carried, CollectedSince);

        var now = display.Rows[0];
        Assert.Equal(SessionHistoryDisplay.Credits(2 * BodyValue), now.Exploration);
        Assert.Equal("10 M", now.Organic);
        Assert.Equal(SessionHistoryDisplay.Credits(2 * BodyValue + 10_000_000), now.Earned);
        Assert.Equal(now.Earned + " unsold", now.Unsold);
        Assert.Equal("2 scans · 1 map", now.ExplorationDetail);
        Assert.Equal("1 species", now.OrganicDetail);
        Assert.NotEqual("—", now.Rate);

        var before = display.Rows[1];
        Assert.Equal("4 M", before.Organic);
        Assert.Equal(SessionHistoryDisplay.Credits(BodyValue), before.Exploration);
        Assert.Equal(SessionHistoryDisplay.Credits(3 * BodyValue + 14_000_000), display.Earned);
    }

    [Fact]
    public void SoldOnly_HasNoUnsoldLine_NorDetails()
    {
        var display = SessionHistoryDisplay.From([Session(0, 2, exploration: 100)], null, Login.AddDays(1),
            ExplorationLedger.Empty, _ => 0m);

        Assert.Equal(string.Empty, display.Rows[0].Unsold);
        Assert.Equal(string.Empty, display.Rows[0].ExplorationDetail);
        Assert.Equal(string.Empty, display.Rows[0].OrganicDetail);
    }

    [Fact]
    public void CarriedSamples_StopBeingPlaced_OnceAllAreCounted()
    {
        var asked = new List<DateTime>();
        var history = Enumerable.Range(0, 50).Reverse().Select(day => Session(day, 1)).ToArray();
        decimal CollectedSince(DateTime start)
        {
            asked.Add(start);
            return start <= Login.AddDays(49) ? 5_000_000m : 0m;
        }

        var display = SessionHistoryDisplay.From(history, null, Login.AddDays(60), null, CollectedSince);

        Assert.Equal("5 M", display.Rows[0].Organic);
        Assert.Equal("—", display.Rows[1].Organic);
        // Everything, then the newest session: the 49 older ones aren't asked
        Assert.Equal(2, asked.Count);
    }

    [Fact]
    public void TradeLoss_ShowsItsSign()
    {
        Assert.Equal("−1.5 M", SessionHistoryDisplay.Credits(-1_500_000));
        Assert.Equal("—", SessionHistoryDisplay.Credits(0));
    }
}
