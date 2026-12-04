using ED.Assistant.Application.State;
using ED.Assistant.Domain.Combat;
using ED.Assistant.Domain.Events;
using ED.Assistant.Presentation.Helpers.Combat;
using ED.Assistant.Presentation.Helpers.Overlay;

namespace ED.Assistant.Tests.Combat;

/// <summary>Unclaimed bounties and combat bonds, through the state applier.</summary>
public sealed class CombatTests
{
    internal const string Arrived =
        """{"timestamp":"2026-12-04T18:00:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10477373803,"JumpDist":7.5}""";

    internal const string ShipBounty =
        """{"timestamp":"2026-12-04T18:05:00Z","event":"Bounty","Rewards":[{"Faction":"Mother Gaia","Reward":120000},{"Faction":"$faction_Federation;","Faction_Localised":"Federation","Reward":30000}],"Target":"viper","TotalReward":150000,"VictimFaction":"Pirates"}""";

    private const string SkimmerBounty =
        """{"timestamp":"2026-12-04T18:06:00Z","event":"Bounty","Target":"Skimmer","VictimFaction":"Pirates","Faction":"Mother Gaia","Reward":5000}""";

    internal const string Bond =
        """{"timestamp":"2026-12-04T18:10:00Z","event":"FactionKillBond","Reward":80000,"AwardingFaction":"Sol Workers' Party","VictimFaction":"Sol Constitution Party"}""";

    private const string RedeemGaia =
        """{"timestamp":"2026-12-04T18:20:00Z","event":"RedeemVoucher","Type":"bounty","Amount":125000,"Factions":[{"Faction":"Mother Gaia","Amount":125000}]}""";

    private const string RedeemBond =
        """{"timestamp":"2026-12-04T18:21:00Z","event":"RedeemVoucher","Type":"CombatBond","Amount":80000,"Faction":"Sol Workers' Party"}""";

    private const string RedeemAllBounties =
        """{"timestamp":"2026-12-04T18:22:00Z","event":"RedeemVoucher","Type":"bounty","Amount":155000,"BrokerPercentage":25.0}""";

    private const string Died = """{"timestamp":"2026-12-04T18:30:00Z","event":"Died","KillerName":"Pirate"}""";

    private const string LoadGame =
        """{"timestamp":"2026-12-04T19:00:00Z","event":"LoadGame","Commander":"Jameson","Ship":"Krait_MkII","Credits":1000}""";

    internal static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    [Fact]
    public async Task Bounties_AddUpByFaction_WithWhereTheyWereEarned()
    {
        var ledger = (await ApplyAsync(Arrived, ShipBounty, SkimmerBounty)).Combat;

        var gaia = ledger.Vouchers[0];
        Assert.Equal(VoucherKind.Bounty, gaia.Kind);
        Assert.Equal("Mother Gaia", gaia.Faction);
        Assert.Equal(125_000, gaia.Amount);
        Assert.Equal(2, gaia.Count);
        Assert.Equal(new[] { "Sol" }, gaia.Systems);
        Assert.Equal("Federation", ledger.Vouchers[1].Faction);
        Assert.Equal(155_000, ledger.Bounties);
        Assert.Equal(2, ledger.Kills);
    }

    [Fact]
    public async Task CombatBonds_AreKeptApart()
    {
        var ledger = (await ApplyAsync(Arrived, ShipBounty, Bond)).Combat;

        Assert.Equal(80_000, ledger.CombatBonds);
        Assert.Equal(150_000, ledger.Bounties);
        Assert.Equal(230_000, ledger.Total);
        Assert.Equal(3, ledger.Vouchers.Count);
    }

    [Fact]
    public async Task CashingIn_ClearsThoseFactions()
    {
        var ledger = (await ApplyAsync(Arrived, ShipBounty, Bond, RedeemGaia, RedeemBond)).Combat;

        var left = Assert.Single(ledger.Vouchers);
        Assert.Equal("Federation", left.Faction);
    }

    [Fact]
    public async Task VoucherWithoutFactions_ClearsEveryVoucherOfItsKind()
    {
        var ledger = (await ApplyAsync(Arrived, ShipBounty, Bond, RedeemAllBounties)).Combat;

        Assert.Equal(VoucherKind.CombatBond, Assert.Single(ledger.Vouchers).Kind);
    }

    [Fact]
    public async Task Death_LosesThemAll_ButKeepsTheKills()
    {
        var ledger = (await ApplyAsync(Arrived, ShipBounty, Bond, Died)).Combat;

        Assert.Empty(ledger.Vouchers);
        Assert.Equal(2, ledger.Kills);
    }

    [Fact]
    public async Task Login_CountsKillsAgain_VouchersStay()
    {
        var ledger = (await ApplyAsync(Arrived, ShipBounty, LoadGame)).Combat;

        Assert.Equal(0, ledger.Kills);
        Assert.Equal(150_000, ledger.Total);
    }

    [Fact]
    public async Task Events_DontCrowdTheRecentEvents_AndSnapshotsShareTheLedger()
    {
        var state = await ApplyAsync(ShipBounty, Bond);

        Assert.Empty(state.RecentEvents);
        Assert.Same(state.Combat, state.CreateSnapshot().Combat);
    }

    [Fact]
    public async Task Display_SaysWhereToCashIn()
    {
        var ledger = (await ApplyAsync(Arrived, ShipBounty, Bond)).Combat;

        var display = CombatDisplay.From(ledger, redeemed: 1_500_000);

        Assert.Equal("0.15 M", display.Bounties);
        Assert.Equal("0.08 M", display.Bonds);
        Assert.Equal("2", display.Kills);
        Assert.Equal("1.5 M", display.Redeemed);
        var bounty = display.Vouchers[0];
        Assert.Equal("Bounty", bounty.Kind);
        Assert.Equal("1 kill", bounty.Count);
        Assert.Equal("A Mother Gaia station, or Interstellar Factors · earned in Sol", bounty.Where);
        var bond = display.Vouchers.Single(v => v.IsBond);
        Assert.Equal("A Sol Workers' Party station in Sol", bond.Where);
    }

    [Fact]
    public void Display_Empty_WithNothingToShow() =>
        Assert.Same(CombatDisplay.Empty, CombatDisplay.From(CombatLedger.Empty, 0));

    [Fact]
    public async Task Overlay_OnlyWithUnclaimedVouchers()
    {
        var ledger = (await ApplyAsync(Arrived, ShipBounty, Bond)).Combat;

        var content = CombatOverlaySection.Content(ledger)!;

        Assert.Equal("VOUCHERS", content.Title);
        Assert.Equal("0.23 M unclaimed", content.Headline);
        Assert.Equal(new[] { "Mother Gaia · 0.12 M", "Sol Workers' Party · 0.08 M bonds", "Federation · 0.03 M" }, content.Lines);
        Assert.Null(CombatOverlaySection.Content(CombatLedger.Empty));
    }
}
