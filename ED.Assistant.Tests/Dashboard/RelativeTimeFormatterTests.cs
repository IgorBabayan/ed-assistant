using ED.Assistant.Presentation.Helpers.Dashboard;

namespace ED.Assistant.Tests.Dashboard;

public class RelativeTimeFormatterTests
{
    private static readonly DateTime Now = new(2026, 3, 10, 12, 0, 0, DateTimeKind.Local);

    [Theory]
    [InlineData(0, "just now")]
    [InlineData(59, "just now")]
    [InlineData(-30, "just now")] // clock skew: a "future" event is just now
    [InlineData(60, "1 min ago")]
    [InlineData(2 * 60 + 30, "2 min ago")]
    [InlineData(59 * 60 + 59, "59 min ago")]
    [InlineData(60 * 60, "1 h ago")]
    [InlineData(23 * 60 * 60 + 59 * 60, "23 h ago")]
    public void Format_RecentEvents(int secondsAgo, string expected)
        => Assert.Equal(expected, RelativeTimeFormatter.Format(Now.AddSeconds(-secondsAgo), Now));

    [Fact]
    public void Format_OlderThanADay_ShowsDateAndTime()
        => Assert.Equal("08.03 09:15", RelativeTimeFormatter.Format(new DateTime(2026, 3, 8, 9, 15, 0), Now));
}
