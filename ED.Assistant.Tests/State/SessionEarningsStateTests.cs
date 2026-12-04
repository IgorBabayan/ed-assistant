using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Tests.State;

/// <summary>Earnings by activity and ended sessions, through the state applier.</summary>
public sealed class SessionEarningsStateTests
{
    private static string LoadGame(string time) =>
        $$"""{"timestamp":"{{time}}","event":"LoadGame","Commander":"Jameson","Ship":"Krait_MkII","Credits":1000}""";

    private static string Shutdown(string time) => $$"""{"timestamp":"{{time}}","event":"Shutdown"}""";

    private static string Jump(string time) =>
        $$"""{"timestamp":"{{time}}","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"JumpDist":7.5}""";

    private static string Voucher(string type, long amount) =>
        $$"""{"timestamp":"2026-12-01T18:30:00Z","event":"RedeemVoucher","Type":"{{type}}","Amount":{{amount}},"Faction":"Mother Gaia"}""";

    private static string Sell(int count, long total, long avgPaid) =>
        $$"""{"timestamp":"2026-12-01T18:40:00Z","event":"MarketSell","MarketID":1,"Type":"gold","Count":{{count}},"SellPrice":{{total / count}},"TotalSale":{{total}},"AvgPricePaid":{{avgPaid}}}""";

    private const string Completed =
        """{"timestamp":"2026-12-01T18:50:00Z","event":"MissionCompleted","Faction":"Mother Gaia","Name":"Mission_Delivery_name","MissionID":1,"Reward":1250000}""";

    private static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    [Fact]
    public async Task Earnings_AreCountedByActivity()
    {
        var state = await ApplyAsync(
            LoadGame("2026-12-01T18:00:00Z"),
            Voucher("bounty", 2_000_000),
            Voucher("CombatBond", 500_000),
            Voucher("settlement", 9_999_999),
            Sell(10, 500_000, 30_000),
            Sell(5, 100_000, 0),
            Completed);

        var session = state.Session!;
        Assert.Equal(2_500_000, session.CombatEarnings);
        Assert.Equal(200_000 + 100_000, session.TradeEarnings);
        Assert.Equal(1_250_000, session.MissionEarnings);
        Assert.Equal(2_500_000 + 300_000 + 1_250_000, session.Earnings);
    }

    [Fact]
    public async Task TradeAtALoss_IsCounted()
    {
        var state = await ApplyAsync(LoadGame("2026-12-01T18:00:00Z"), Sell(10, 100_000, 20_000));

        Assert.Equal(-100_000, state.Session!.TradeEarnings);
    }

    [Fact]
    public async Task NextLogin_EndsThePreviousSession_AtItsLastLine()
    {
        var state = await ApplyAsync(
            LoadGame("2026-12-01T18:00:00Z"),
            Jump("2026-12-01T19:30:00Z"),
            // The game crashed: no Shutdown
            LoadGame("2026-12-02T10:00:00Z"));

        var past = Assert.Single(state.PastSessions);
        Assert.Equal(new DateTime(2026, 12, 1, 18, 0, 0, DateTimeKind.Utc), past.Start);
        Assert.Equal(new DateTime(2026, 12, 1, 19, 30, 0, DateTimeKind.Utc), past.End);
        Assert.Equal(1, past.Jumps);
        Assert.Null(state.Session!.End);
    }

    [Fact]
    public async Task Shutdown_EndsTheSession_AndTheNextLoginKeepsThatEnd()
    {
        var state = await ApplyAsync(
            LoadGame("2026-12-01T18:00:00Z"),
            Shutdown("2026-12-01T20:00:00Z"),
            LoadGame("2026-12-02T10:00:00Z"));

        Assert.Equal(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc), Assert.Single(state.PastSessions).End);
    }

    [Fact]
    public async Task Snapshot_SharesThePastSessions()
    {
        var state = await ApplyAsync(LoadGame("2026-12-01T18:00:00Z"), LoadGame("2026-12-02T10:00:00Z"));

        Assert.Same(state.PastSessions, state.CreateSnapshot().PastSessions);
    }

    [Fact]
    public async Task VouchersAndSales_DontCrowdTheRecentEvents()
    {
        var state = await ApplyAsync(Voucher("bounty", 1), Sell(1, 10, 1));

        Assert.Empty(state.RecentEvents);
    }
}
