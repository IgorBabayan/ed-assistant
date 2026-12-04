using ED.Assistant.Application.Evaluation;
using ED.Assistant.Domain.Session;
using ED.Assistant.Presentation.Helpers.Dashboard;

namespace ED.Assistant.Tests.Session;

/// <summary>Session time, earnings per hour, and the dashboard strip that shows them.</summary>
public sealed class SessionStatsTests
{
    private static readonly DateTime Login = new(2026, 12, 4, 6, 0, 0, DateTimeKind.Utc);

    private static SessionStats Played() => new SessionStats(Login)
    {
        Jumps = 37,
        Distance = 1512.4,
        BodiesScanned = 1042,
        BodiesMapped = 6,
        SpeciesAnalysed = 3,
        ExplorationEarnings = 112_500_000,
        OrganicEarnings = 200_000_000
    };

    [Fact]
    public void Duration_RunsToNow_OrToTheShutdown()
    {
        var session = new SessionStats(Login);

        Assert.Equal(TimeSpan.FromMinutes(90), session.Duration(Login.AddMinutes(90)));
        Assert.Equal(TimeSpan.Zero, session.Duration(Login.AddMinutes(-5)));
        Assert.Equal(TimeSpan.FromMinutes(30), (session with { End = Login.AddMinutes(30) }).Duration(Login.AddHours(5)));
    }

    [Fact]
    public void Earnings_AddEveryActivity_TradeLossesIncluded()
    {
        var session = Played() with { MissionEarnings = 4_000_000, CombatEarnings = 2_500_000, TradeEarnings = -500_000 };

        Assert.Equal(312_500_000 + 4_000_000 + 2_500_000 - 500_000, session.Earnings);
    }

    [Fact]
    public void CreditsPerHour_AfterTheFirstMinutes()
    {
        var session = Played();

        Assert.Null(session.CreditsPerHour(Login.AddMinutes(4)));
        Assert.Equal(312_500_000, session.Earnings);
        Assert.Equal(125_000_000, session.CreditsPerHour(Login.AddHours(2.5))!.Value, 3);
    }

    [Fact]
    public void CreditsPerHour_CountsTheCollectedSamples()
    {
        var session = new SessionStats(Login);

        Assert.Equal(400_000_000, session.CreditsPerHour(Login.AddHours(2), 800_000_000)!.Value, 3);
        Assert.Null(session.CreditsPerHour(Login.AddMinutes(4), 800_000_000));
    }

    [Fact]
    public void Display_NoSession_IsHidden()
    {
        Assert.Same(SessionDisplay.Hidden, SessionDisplay.From(null, Login, 5));
        Assert.Same(SessionDisplay.Hidden, SessionDisplay.From(null, Login, new FakeUnsold(5, 5)));
        Assert.False(SessionDisplay.Hidden.IsVisible);
    }

    [Fact]
    public void Display_ShowsTheSession()
    {
        var display = SessionDisplay.From(Played(), Login.AddMinutes(134), 180_000_000);

        Assert.True(display.IsVisible);
        Assert.Equal("2 h 14 m", display.Duration);
        Assert.Equal("37 jumps · 1,512 ly", display.Travel);
        Assert.Equal("1,042 scanned · 6 mapped · 3 species", display.Discoveries);
        Assert.Equal("312.5 M", display.Earned);
        Assert.Equal("139.93 M/h", display.Rate);
        Assert.Equal("180 M", display.Unsold);
        Assert.True(display.IsAtRisk);
    }

    [Fact]
    public void Display_EarlyInTheSession_AndWithNothingCarried()
    {
        var display = SessionDisplay.From(new SessionStats(Login) { Jumps = 1, Deaths = 1 }, Login.AddMinutes(3), (decimal?)null);

        Assert.Equal("3 m · 1 death", display.Duration);
        Assert.Equal("1 jump · 0 ly", display.Travel);
        Assert.Equal(("—", "—", "—"), (display.Earned, display.Rate, display.Unsold));
        Assert.False(display.IsAtRisk);
    }

    [Fact]
    public void Display_SamplesCollectedButNotSold_AreEarned()
    {
        // Exobiology without a sale yet: the species taken this session are what was earned
        var session = new SessionStats(Login) { SpeciesAnalysed = 13 };

        var display = SessionDisplay.From(session, Login.AddHours(2), 1_370_000_000, 1_370_000_000);

        Assert.Equal("1.37 B", display.Earned);
        Assert.Equal("685 M/h", display.Rate);
        Assert.Equal("1.37 B", display.Unsold);
    }

    [Fact]
    public void Display_AddsTheCollectedSamples_ToTheSales()
    {
        var display = SessionDisplay.From(Played(), Login.AddHours(2.5), 180_000_000, 87_500_000);

        Assert.Equal("400 M", display.Earned);
        Assert.Equal("160 M/h", display.Rate);
        Assert.Equal("180 M", display.Unsold);
    }

    [Fact]
    public void Display_FromTheUnsoldService_TakesOnlyThisSessionsSamples()
    {
        var unsold = new FakeUnsold(500_000_000, 120_000_000);

        var display = SessionDisplay.From(new SessionStats(Login), Login.AddHours(1), unsold);

        Assert.Equal<DateTime?>(Login, unsold.AskedSince);
        Assert.Equal("120 M", display.Earned);
        Assert.Equal("500 M", display.Unsold);

        var noService = SessionDisplay.From(new SessionStats(Login), Login.AddHours(1), (IUnsoldDataService?)null);
        Assert.Equal(("—", "—"), (noService.Earned, noService.Unsold));
    }

    private sealed class FakeUnsold(decimal? value, decimal collected) : IUnsoldDataService
    {
        public DateTime? AskedSince { get; private set; }
        public decimal? UnsoldOrganicValue => value;
        public decimal CollectedSince(DateTime start) { AskedSince = start; return collected; }
        public event EventHandler? Changed { add { } remove { } }
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public void Display_AfterShutdown()
    {
        var display = SessionDisplay.From(new SessionStats(Login, Login.AddMinutes(45)) { Deaths = 2 }, Login.AddHours(9), 49_000_000);

        Assert.Equal("45 m · game closed · 2 deaths", display.Duration);
        Assert.Equal("49 M", display.Unsold);
        Assert.False(display.IsAtRisk);
    }
}
