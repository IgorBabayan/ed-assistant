using System.Text.Json;
using ED.Assistant.Domain.Events;
using ED.Assistant.Domain.Missions;
using ED.Assistant.Presentation.Helpers.Missions;
using ED.Assistant.Presentation.Helpers.Overlay;

namespace ED.Assistant.Tests.Missions;

public sealed class MissionDisplayTests
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
    private static readonly DateTime Now = MissionLogTests.Now;

    private static MissionLog Log(params (long Id, string Expiry, string Name)[] missions) => missions.Aggregate(MissionLog.Empty,
        (log, m) => log.Accept(JsonSerializer.Deserialize<MissionAcceptedEvent>(
            MissionLogTests.Accepted(m.Id, m.Expiry, m.Name, system: "S" + m.Id), Options)!));

    [Theory]
    [InlineData(null, "No expiry")]
    [InlineData(0.0, "Expired")]
    [InlineData(0.5, "< 1 m")]
    [InlineData(42.0, "42 m")]
    [InlineData(192.0, "3 h 12 m")]
    [InlineData(3120.0, "2 d 4 h")]
    public void TimeLeft(double? minutes, string text) =>
        Assert.Equal(text, MissionDisplay.TimeLeft(minutes is { } m ? TimeSpan.FromMinutes(m) : null));

    [Theory]
    [InlineData(null, MissionUrgency.None)]
    [InlineData(0.0, MissionUrgency.Expired)]
    [InlineData(30.0, MissionUrgency.Urgent)]
    [InlineData(300.0, MissionUrgency.Soon)]
    [InlineData(600.0, MissionUrgency.None)]
    public void Urgency(double? minutes, MissionUrgency urgency) =>
        Assert.Equal(urgency, MissionDisplay.UrgencyOf(minutes is { } m ? TimeSpan.FromMinutes(m) : null));

    [Fact]
    public void Row_ShowsWhereWhatAndHowLong()
    {
        var mission = new Mission(1, "Deliver Gold", "Mother Gaia", "Sol", "Abraham Lincoln", Now.AddMinutes(42), 1_200_000, IsRedirected: true);

        var row = MissionDisplay.Row(mission, Now);

        Assert.Equal("Sol", row.DestinationSystem);
        Assert.Equal("Abraham Lincoln", row.DestinationStation);
        Assert.Equal("42 m", row.TimeLeft);
        Assert.Equal("1.2 M", row.Reward);
        Assert.Equal("Hand in", row.Status);
        Assert.True(row.IsUrgent);
        Assert.False(row.IsSoon);
    }

    [Fact]
    public void Row_WithoutDestination_ShowsADash()
    {
        var row = MissionDisplay.Row(new Mission(1, "Courier", "", "", "", null, 0), Now);

        Assert.Equal("—", row.DestinationSystem);
        Assert.False(row.HasStation);
        Assert.Equal("—", row.Reward);
        Assert.Equal("", row.Expires);
    }

    [Fact]
    public void Overlay_IsHiddenWithoutMissions() =>
        Assert.Null(MissionsOverlaySection.Content(MissionLog.Empty, Now));

    [Fact]
    public void Overlay_HeadsWithTheNextDestination_AndListsTheSoonest()
    {
        var log = Log(
            (1, "2026-01-01T10:30:00Z", "A"),
            (2, "2026-01-01T12:00:00Z", "B"),
            (3, "2026-01-02T10:00:00Z", "C"),
            (4, "2026-01-03T10:00:00Z", "D"));

        var content = MissionsOverlaySection.Content(log, Now)!;

        Assert.Equal("MISSIONS (4)", content.Title);
        Assert.Equal("S1", content.Headline);
        Assert.True(content.CopyHeadline);
        Assert.Equal(new[] { "30 m · A", "2 h 0 m · B", "1 d 0 h · C", "+1 more" }, content.Lines);
    }

    [Fact]
    public void Overlay_SkipsExpiredMissionsForTheHeadline()
    {
        var log = Log((1, "2026-01-01T09:30:00Z", "Late"), (2, "2026-01-01T12:00:00Z", "B"));

        Assert.Equal("S2", MissionsOverlaySection.Content(log, Now)!.Headline);
    }
}
