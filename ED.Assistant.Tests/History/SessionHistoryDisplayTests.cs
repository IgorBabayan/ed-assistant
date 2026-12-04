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

    [Fact]
    public void TradeLoss_ShowsItsSign()
    {
        Assert.Equal("−1.5 M", SessionHistoryDisplay.Credits(-1_500_000));
        Assert.Equal("—", SessionHistoryDisplay.Credits(0));
    }
}
