using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Powerplay;
using ED.Assistant.Presentation.Helpers.Overlay;
using ED.Assistant.Presentation.Helpers.Powerplay;

namespace ED.Assistant.Tests.Powerplay;

/// <summary>The pledge, merits, rank and the current system's Powerplay state, through the state applier.</summary>
public sealed class PowerplayTests
{
    internal static readonly DateTime Login = new(2026, 12, 4, 18, 0, 0, DateTimeKind.Utc);

    internal const string Status =
        """{"timestamp":"2026-12-04T18:00:00Z","event":"Powerplay","Power":"Nakato Kaine","Rank":6,"Merits":20000,"TimePledged":86400}""";

    internal const string Merits =
        """{"timestamp":"2026-12-04T18:10:00Z","event":"PowerplayMerits","Power":"Nakato Kaine","MeritsGained":1240,"TotalMerits":21240}""";

    private const string RankUp = """{"timestamp":"2026-12-04T18:20:00Z","event":"PowerplayRank","Power":"Nakato Kaine","Rank":7}""";

    private const string Salary = """{"timestamp":"2026-12-04T18:30:00Z","event":"PowerplaySalary","Power":"Nakato Kaine","Amount":2500000}""";

    private const string Leave = """{"timestamp":"2026-12-04T18:40:00Z","event":"PowerplayLeave","Power":"Nakato Kaine"}""";

    private const string Defect = """{"timestamp":"2026-12-04T18:40:00Z","event":"PowerplayDefect","FromPower":"Nakato Kaine","ToPower":"Edmund Mahon"}""";

    private const string LoadGame =
        """{"timestamp":"2026-12-04T19:00:00Z","event":"LoadGame","Commander":"Jameson","Ship":"Krait_MkII","Credits":1000}""";

    internal const string Fortified =
        """{"timestamp":"2026-12-04T18:05:00Z","event":"FSDJump","StarSystem":"Kaine Prime","SystemAddress":42,"JumpDist":12.5,"ControllingPower":"Nakato Kaine","Powers":["Nakato Kaine","Edmund Mahon"],"PowerplayState":"Fortified","PowerplayStateControlProgress":0.4237,"PowerplayStateReinforcement":12345,"PowerplayStateUndermining":678}""";

    private const string Contested =
        """{"timestamp":"2026-12-04T18:06:00Z","event":"Location","StarSystem":"Border","SystemAddress":43,"Powers":["Nakato Kaine","Edmund Mahon"],"PowerplayState":"Unoccupied","PowerplayConflictProgress":[{"Power":"Edmund Mahon","ConflictProgress":0.2},{"Power":"Nakato Kaine","ConflictProgress":0.55}]}""";

    private const string NoPowerplay =
        """{"timestamp":"2026-12-04T18:07:00Z","event":"FSDJump","StarSystem":"Nowhere","SystemAddress":44,"JumpDist":5.0}""";

    internal static async Task<JournalState> ApplyAsync(params string[] lines)
    {
        var state = new JournalState();
        await new JournalStateApplier().ApplyFromLinesAsync(state, TestLines.From(lines));
        return state;
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 2_000)]
    [InlineData(3, 5_000)]
    [InlineData(4, 9_000)]
    [InlineData(5, 15_000)]
    [InlineData(8, 39_000)]
    public void MeritsForRank(int rank, long merits) => Assert.Equal(merits, PowerplayStatus.MeritsForRank(rank));

    [Fact]
    public async Task Status_MeritsAndRank_AreFollowed()
    {
        var status = (await ApplyAsync(Status, Merits, RankUp, Salary)).Powerplay;

        Assert.Equal("Nakato Kaine", status.Power);
        Assert.Equal(7, status.Rank);
        Assert.Equal(21_240, status.Merits);
        Assert.Equal(1_240, status.SessionMerits);
        Assert.Equal(2_500_000, status.SessionSalary);
        Assert.Equal(TimeSpan.FromDays(1), status.Pledged);
        Assert.Equal(TimeSpan.FromDays(1).Add(TimeSpan.FromHours(2)), status.PledgedAtTime(Login.AddHours(2)));
    }

    [Fact]
    public async Task NextRank_ProgressAndMeritsLeft()
    {
        var status = (await ApplyAsync(Status, Merits)).Powerplay;

        // Rank 6 needs 23,000, rank 7 31,000: 21,240 is below rank 6's threshold, so 0% on the way to 7
        Assert.Equal(31_000 - 21_240, status.MeritsToNextRank);
        Assert.Equal(0, status.RankProgress);

        var further = status with { Merits = 27_000 };
        Assert.Equal(50, further.RankProgress);
    }

    [Fact]
    public async Task Leave_EndsThePledge_ButKeepsTheSystem()
    {
        var status = (await ApplyAsync(Status, Fortified, Leave)).Powerplay;

        Assert.False(status.IsPledged);
        Assert.Null(status.MeritsToNextRank);
        Assert.Equal("Kaine Prime", status.System?.SystemName);
    }

    [Fact]
    public async Task Defect_StartsAgainWithTheNewPower()
    {
        var status = (await ApplyAsync(Status, Defect)).Powerplay;

        Assert.Equal("Edmund Mahon", status.Power);
        Assert.Equal(1, status.Rank);
        Assert.Equal(0, status.Merits);
    }

    [Fact]
    public async Task Login_StartsTheSessionCountersAgain()
    {
        var status = (await ApplyAsync(Status, Merits, Salary, LoadGame)).Powerplay;

        Assert.Equal(0, status.SessionMerits);
        Assert.Equal(0, status.SessionSalary);
        Assert.Equal(21_240, status.Merits);
    }

    [Fact]
    public async Task Jump_ReadsWhoHoldsTheSystem()
    {
        var system = (await ApplyAsync(Fortified)).Powerplay.System!;

        Assert.Equal("Kaine Prime", system.SystemName);
        Assert.Equal("Nakato Kaine", system.ControllingPower);
        Assert.Equal("Fortified", system.State);
        Assert.Equal(0.4237, system.ControlProgress);
        Assert.Equal(12_345, system.Reinforcement);
        Assert.Equal(678, system.Undermining);
        Assert.True(system.HasPowerplay);
    }

    [Fact]
    public async Task Location_ReadsTheConflict_MostFirst()
    {
        var system = (await ApplyAsync(Contested)).Powerplay.System!;

        Assert.Null(system.ControllingPower);
        Assert.Equal(new[] { "Nakato Kaine", "Edmund Mahon" }, system.Conflict.Select(c => c.Power));
    }

    [Fact]
    public async Task SystemWithoutPowerplay_HasNone()
    {
        var system = (await ApplyAsync(Fortified, NoPowerplay)).Powerplay.System!;

        Assert.Equal("Nowhere", system.SystemName);
        Assert.False(system.HasPowerplay);
    }

    [Fact]
    public async Task Events_DontCrowdTheRecentEvents_AndSnapshotsShareTheStatus()
    {
        var state = await ApplyAsync(Status, Merits, RankUp, Salary);

        Assert.Empty(state.RecentEvents);
        Assert.Same(state.Powerplay, state.CreateSnapshot().Powerplay);
    }

    [Fact]
    public async Task Display_ShowsThePledgeAndTheSystem()
    {
        var status = (await ApplyAsync(Status, Fortified, Merits)).Powerplay;

        var display = PowerplayDisplay.From(status, Login.AddHours(2));

        Assert.True(display.IsPledged);
        Assert.Equal("Nakato Kaine", display.Power);
        Assert.Equal("Rank 6", display.Rank);
        Assert.Equal("21,240", display.Merits);
        Assert.Equal("+1,240 this session", display.SessionMerits);
        Assert.Equal("9,760 merits to rank 7", display.NextRank);
        Assert.Equal("1 d 2 h", display.Pledged);
        Assert.Equal("Kaine Prime", display.SystemName);
        Assert.Equal("42.4%", display.Control);
        Assert.Equal(42.4, display.ControlPercent);
        Assert.Equal("Reinforced 12,345 · undermined 678", display.Activity);
        Assert.Equal("Also present: Edmund Mahon", display.OtherPowers);
        Assert.True(display.IsOwnSystem);
    }

    [Fact]
    public void Display_Empty_WhenNotPledgedAndNoPowerplayAround() =>
        Assert.Same(PowerplayDisplay.Empty, PowerplayDisplay.From(PowerplayStatus.Empty, Login));

    [Fact]
    public async Task Overlay_OnlyWhilePledged()
    {
        var status = (await ApplyAsync(Status, Fortified, Merits)).Powerplay;

        var content = PowerplayOverlaySection.Content(status, Login)!;

        Assert.Equal("POWERPLAY", content.Title);
        Assert.Equal("+1,240 merits", content.Headline);
        Assert.Equal(new[] { "Rank 6 · 9,760 merits to rank 7", "Fortified · Nakato Kaine 42.4%" }, content.Lines);
        Assert.Null(PowerplayOverlaySection.Content(PowerplayStatus.Empty, Login));
    }
}
