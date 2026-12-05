using ED.Assistant.Application.State;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Enums;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Ranks;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.Helpers.Engineers;

namespace ED.Assistant.Tests.Engineering;

/// <summary>Engineers (catalog, progress, who crafts a goal) and ranks (progress, promotions, reputation).</summary>
public sealed class EngineersAndRanksTests
{
    internal const string EngineersAtLogin = """
        {"timestamp":"2026-12-05T10:00:00Z","event":"EngineerProgress","Engineers":[
         {"Engineer":"Felicity Farseer","EngineerID":300100,"Progress":"Unlocked","RankProgress":0,"Rank":5},
         {"Engineer":"Elvira Martuuk","EngineerID":300160,"Progress":"Unlocked","RankProgress":45,"Rank":3},
         {"Engineer":"Tod 'The Blaster' McQuinn","EngineerID":300260,"Progress":"Invited"},
         {"Engineer":"The Dweller","EngineerID":300180,"Progress":"Barred"},
         {"Engineer":"Domino Green","EngineerID":400002,"Progress":"Unlocked","RankProgress":0,"Rank":1}]}
        """;

    internal const string RanksAtLogin =
        """{"timestamp":"2026-12-05T10:00:01Z","event":"Rank","Combat":3,"Trade":8,"Explore":13,"Soldier":0,"Exobiologist":9,"Empire":12,"Federation":2,"CQC":0}""";

    internal const string ProgressAtLogin =
        """{"timestamp":"2026-12-05T10:00:02Z","event":"Progress","Combat":38,"Trade":100,"Explore":100,"Soldier":0,"Exobiologist":56,"Empire":12,"Federation":4,"CQC":0}""";

    internal const string ReputationAtLogin =
        """{"timestamp":"2026-12-05T10:00:03Z","event":"Reputation","Empire":95.5,"Federation":-40.0,"Alliance":20.25,"Independent":0.0}""";

    private const string ElviraGradeUp =
        """{"timestamp":"2026-12-05T11:00:00Z","event":"EngineerProgress","Engineer":"Elvira Martuuk","EngineerID":300160,"Rank":4,"RankProgress":0}""";

    private const string TodUnlocked =
        """{"timestamp":"2026-12-05T11:05:00Z","event":"EngineerProgress","Engineer":"Tod 'The Blaster' McQuinn","EngineerID":300260,"Progress":"Unlocked","Rank":1,"RankProgress":0}""";

    private const string CombatPromotion = """{"timestamp":"2026-12-05T11:10:00Z","event":"Promotion","Combat":4}""";

    internal static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    private static EngineeringGoal Fsd(int grade) => EngineeringGoal.ForBlueprint("Frame shift drive", "FSD_LongRange", grade, 1);

    // Catalog

    [Theory]
    [InlineData("Tod 'The Blaster' McQuinn", "tod mcquinn")]
    [InlineData("Tod McQuinn", "tod mcquinn")]
    [InlineData("  Felicity   Farseer ", "felicity farseer")]
    public void EngineerKey_IgnoresNicknamesCaseAndSpacing(string name, string key) => Assert.Equal(key, EngineerCatalog.Key(name));

    [Fact]
    public void Catalog_HasEveryEngineer_WithTheirBase()
    {
        Assert.Equal(25, EngineerCatalog.Engineers.Count(e => e.Kind == EngineerKind.Ship));
        Assert.Equal(13, EngineerCatalog.Engineers.Count(e => e.Kind == EngineerKind.OnFoot));

        var felicity = EngineerCatalog.Find("felicity farseer");
        Assert.NotNull(felicity);
        Assert.Equal("Deciat", felicity.StarSystem);
        Assert.Equal("Farseer Inc", felicity.Base);
        Assert.Same(EngineerCatalog.Find("Tod McQuinn"), EngineerCatalog.Find("Tod 'The Blaster' McQuinn"));
    }

    [Fact]
    public void Catalog_KnowsWhoEngineersABlueprint_BestFirst()
    {
        var fsd = EngineerCatalog.For("Frame shift drive", "FSD_LongRange");

        Assert.Contains(new EngineerGrade("Felicity Farseer", 5), fsd);
        Assert.Contains(new EngineerGrade("Elvira Martuuk", 5), fsd);
        Assert.Equal(fsd.OrderByDescending(e => e.MaxGrade), fsd);
        Assert.Empty(EngineerCatalog.For("Frame shift drive", "No_Such_Blueprint"));
        Assert.Empty(EngineerCatalog.For(null, null));
    }

    [Fact]
    public void Catalog_EveryEngineerOfABlueprint_IsAShipEngineerWeKnow()
    {
        foreach (var module in EngineeringCatalog.Modules)
        {
            foreach (var key in module.BlueprintKeys)
            {
                foreach (var (engineer, grade) in EngineerCatalog.For(module.Name, key))
                {
                    Assert.Equal(EngineerKind.Ship, EngineerCatalog.Find(engineer)?.Kind);
                    Assert.InRange(grade, 1, 5);
                }
            }
        }
    }

    // Journal state

    [Fact]
    public async Task EngineerProgress_LoginList_ThenUpdates()
    {
        var state = await ApplyAsync(EngineersAtLogin, ElviraGradeUp, TodUnlocked);
        var roster = state.Engineers;

        Assert.True(roster.IsKnown);
        Assert.Equal(5, roster.Count);
        var elvira = roster.Find("Elvira Martuuk")!;
        Assert.Equal(EngineerAccess.Unlocked, elvira.Access); // kept: the grade-up line doesn't repeat it
        Assert.Equal(4, elvira.Grade);
        Assert.Equal(0, elvira.GradeProgress);
        Assert.True(roster.Find("Tod McQuinn")!.IsUnlocked);
        Assert.Equal(EngineerAccess.Barred, roster.Find("The Dweller")!.Access);
        Assert.Null(roster.Find("Lori Jameson"));
        Assert.Equal(4, roster.UnlockedCount);
    }

    [Fact]
    public async Task EngineerProgress_SameLineTwice_KeepsTheRoster()
    {
        var once = (await ApplyAsync(EngineersAtLogin, ElviraGradeUp)).Engineers;

        Assert.Same(once, once.With(new EngineerProgressItem { Engineer = "Elvira Martuuk", Rank = 4, RankProgress = 0 }));
    }

    [Fact]
    public void Standing_GradeForABlueprint_IsCappedByBoth()
    {
        var grade3 = new EngineerStanding("Elvira Martuuk", EngineerAccess.Unlocked, 3, 45);

        Assert.Equal(3, grade3.GradeFor(5));
        Assert.Equal(2, grade3.GradeFor(2));
        Assert.Equal(0, (grade3 with { Access = EngineerAccess.Invited }).GradeFor(5));
    }

    [Fact]
    public async Task Ranks_ProgressAndReputation_AreFollowed()
    {
        var ranks = (await ApplyAsync(RanksAtLogin, ProgressAtLogin, ReputationAtLogin)).CommanderRanks;

        Assert.Equal(3, ranks.Level(RankKind.Combat));
        Assert.Equal(13, ranks.Level(RankKind.Explore));
        Assert.Equal(38, ranks.Progress(RankKind.Combat));
        Assert.Equal(new SuperpowerReputation(95.5, -40, 20.25, 0), ranks.Reputation);
    }

    [Fact]
    public async Task Promotion_RaisesTheRank_AndTheDashboardsRanks()
    {
        var state = await ApplyAsync(RanksAtLogin, ProgressAtLogin, CombatPromotion);

        Assert.Equal(4, state.CommanderRanks.Level(RankKind.Combat));
        Assert.Equal(0, state.CommanderRanks.Progress(RankKind.Combat));
        Assert.Equal(56, state.CommanderRanks.Progress(RankKind.Exobiologist));
        Assert.Equal(4, state.Ranks!.Combat);
        Assert.Equal(8, state.Ranks.Trade);
    }

    [Fact]
    public async Task LoginEvents_AreNotRecentEvents_ButAPromotionIs()
    {
        var state = await ApplyAsync(EngineersAtLogin, ProgressAtLogin, ReputationAtLogin, CombatPromotion);

        Assert.Equal(new[] { "Promotion" }, state.RecentEvents.Select(e => e.Event).ToArray());
    }

    [Fact]
    public async Task Snapshot_SharesRanksAndEngineers()
    {
        var state = await ApplyAsync(EngineersAtLogin, RanksAtLogin);
        var snapshot = state.CreateSnapshot();

        Assert.Same(state.Engineers, snapshot.Engineers);
        Assert.Same(state.CommanderRanks, snapshot.CommanderRanks);
    }

    // Rank names

    [Theory]
    [InlineData(8, "Elite")]
    [InlineData(9, "Elite I")]
    [InlineData(13, "Elite V")]
    [InlineData(7, "Pioneer")]
    public void ExploreRanks_HaveEliteBeforeEliteI(int level, string name) =>
        Assert.Equal(name, ((ExploreRankEnum)level).GetDisplayName());

    [Fact]
    public void EliteRanks_RunToEliteV()
    {
        Assert.Equal("Elite", ((CombatRankEnum)8).GetDisplayName());
        Assert.Equal("Elite V", ((CombatRankEnum)13).GetDisplayName());
        Assert.Equal("Elite", ((TradeRankEnum)8).GetDisplayName());
        Assert.Equal("Elite", ((SoldierRankEnum)8).GetDisplayName());
        Assert.Equal("Elite", ((ExobiologistRankEnum)8).GetDisplayName());
    }

    [Theory]
    [InlineData(0, "Helpless")]
    [InlineData(3, "Semi Professional")]
    [InlineData(8, "Elite")]
    public void CqcRanks_AreTheGamesRanks(int level, string name) =>
        Assert.Equal(name, ((CQCRankEnum)level).GetDisplayName());

    // Who crafts a goal

    [Fact]
    public void Advice_WithoutProgress_NamesTheEngineers()
    {
        // Six engineers take it to grade 1: three are named
        var advice = EngineerAdvisor.For(Fsd(1), EngineerRoster.Empty);

        Assert.False(advice.IsReady);
        Assert.StartsWith("Engineers: Elvira Martuuk, Felicity Farseer, Mel Brandon +", advice.Text);
        Assert.EndsWith("more", advice.Text);
    }

    [Fact]
    public async Task Advice_UnlockedFarEnough_IsReady_WithTheSystem()
    {
        var roster = (await ApplyAsync(EngineersAtLogin)).Engineers;

        var advice = EngineerAdvisor.For(Fsd(5), roster);

        Assert.True(advice.IsReady);
        Assert.Equal("Ready at Felicity Farseer (Deciat)", advice.Text);
    }

    [Fact]
    public async Task Advice_UnlockedNotFarEnough_SaysWhatToUnlock()
    {
        var roster = (await ApplyAsync(EngineersAtLogin)).Engineers.With(
            new EngineerProgressItem { Engineer = "Felicity Farseer", Progress = "Invited" });

        var advice = EngineerAdvisor.For(Fsd(5), roster);

        Assert.False(advice.IsReady);
        Assert.Equal("Unlock grade 5 with Elvira Martuuk", advice.Text);
        Assert.True(EngineerAdvisor.For(Fsd(3), roster).IsReady);
    }

    [Fact]
    public async Task Advice_NobodyUnlocked_SaysSo()
    {
        var roster = (await ApplyAsync("""{"timestamp":"2026-12-05T10:00:00Z","event":"EngineerProgress","Engineers":[{"Engineer":"Lori Jameson","Progress":"Known"}]}""")).Engineers;

        Assert.StartsWith("Not unlocked yet: ", EngineerAdvisor.For(Fsd(5), roster).Text);
    }

    [Fact]
    public async Task Advice_Experimental_NeedsAnEngineerOfTheModule()
    {
        var roster = (await ApplyAsync(EngineersAtLogin)).Engineers;

        var advice = EngineerAdvisor.For(EngineeringGoal.ForExperimental("Frame shift drive", "special_fsd_heavy"), roster);

        Assert.True(advice.IsReady);
        Assert.Contains("Felicity Farseer (Deciat)", advice.Text);
    }

    [Fact]
    public void Advice_UnknownModule_SaysNothing() =>
        Assert.Same(EngineerAdvice.None, EngineerAdvisor.For(EngineeringGoal.ForBlueprint("Nothing", "Nope", 1, 1), EngineerRoster.Empty));

    // The page's display

    [Theory]
    [InlineData(-95, "Hostile")]
    [InlineData(-40, "Unfriendly")]
    [InlineData(0, "Neutral")]
    [InlineData(10, "Cordial")]
    [InlineData(50, "Friendly")]
    [InlineData(95, "Allied")]
    public void Reputation_UsesTheGamesBands(double value, string standing) =>
        Assert.Equal(standing, EngineersDisplay.StandingName(value));

    [Fact]
    public async Task Display_ShowsRanksReputationAndEngineers()
    {
        var state = await ApplyAsync(EngineersAtLogin, RanksAtLogin, ProgressAtLogin, ReputationAtLogin);

        var display = EngineersDisplay.From(state.CommanderRanks, state.Engineers, [Fsd(1), Fsd(5)]);

        var explore = display.Ranks.Single(r => r.Name == "Exploration");
        Assert.Equal("Elite V", explore.Level);
        Assert.True(explore.IsTop);
        Assert.Equal("Top", explore.PercentText);
        var combat = display.Ranks.Single(r => r.Name == "Combat");
        Assert.Equal("Competent", combat.Level);
        Assert.Equal("38%", combat.PercentText);
        Assert.Equal("Exploration: Elite V", display.TopRank);

        var empire = display.Reputation.Single(r => r.Superpower == "Empire");
        Assert.Equal("Allied", empire.Standing);
        Assert.Equal("+95.5", empire.Value);
        Assert.True(display.Reputation.Single(r => r.Superpower == "Federation").IsHostile);

        Assert.Equal("2 of 25", display.ShipUnlocked);
        Assert.Equal("1 of 13", display.OnFootUnlocked);
        Assert.Equal("2 of 2 ready", display.PlanReady);

        // Unlocked first, best grade first; barred last; never met in between
        Assert.Equal("Felicity Farseer", display.ShipEngineers[0].Name);
        Assert.Equal("Elvira Martuuk", display.ShipEngineers[1].Name);
        Assert.Equal("Grade 3 · 45%", display.ShipEngineers[1].Grade);
        Assert.Equal("The Dweller", display.ShipEngineers[^1].Name);
        Assert.True(display.ShipEngineers[^1].IsBarred);
        Assert.Equal("Not met", display.ShipEngineers.Single(e => e.Name == "Lori Jameson").Status);

        // The plan counts a blueprint once, at its highest grade
        Assert.Equal("Frame shift drive G5", display.ShipEngineers[0].Planned);
        Assert.False(display.ShipEngineers.Single(e => e.Name == "Lori Jameson").IsPlanned);
    }

    [Fact]
    public void Display_WithoutAJournal_SaysSo()
    {
        var display = EngineersDisplay.From(CommanderRanks.Empty, EngineerRoster.Empty, []);

        Assert.False(display.HasRanks);
        Assert.False(display.HasReputation);
        Assert.False(display.HasEngineers);
        Assert.Equal("—", display.ShipUnlocked);
        Assert.Equal("—", display.PlanReady);
        Assert.Equal(25, display.ShipEngineers.Count);
        Assert.All(display.ShipEngineers, e => Assert.Equal("Not met", e.Status));
    }
}
