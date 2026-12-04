using ED.Assistant.Domain.Events;

namespace ED.Assistant.Tests.Journal;

public class JournalLineTests
{
    [Theory]
    [InlineData("""{"timestamp":"2026-01-01T00:00:00Z","event":"Scan"}""", "Scan")]
    [InlineData("""{"event":"FSDJump","timestamp":"2026-01-01T00:00:00Z"}""", "FSDJump")]
    [InlineData("""{"event":"Scan"}""", "Scan")]
    public void ReadEventName_ReturnsTopLevelEvent(string line, string expected)
        => Assert.Equal(expected, JournalLine.ReadEventName(line));

    [Fact]
    public void ReadEventName_IgnoresNestedEventProperties()
    {
        const string line = """{"timestamp":"x","Data":{"event":"Inner"},"List":[{"event":"InList"}],"event":"Outer"}""";

        Assert.Equal("Outer", JournalLine.ReadEventName(line));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("""{"timestamp":"x","event":""")]
    [InlineData("[1,2,3]")]
    [InlineData("""{"timestamp":"x"}""")]
    public void ReadEventName_ReturnsNull_ForMissingOrInvalidInput(string? line)
        => Assert.Null(JournalLine.ReadEventName(line));

    // Longer than the prefix the reader tries first
    private static readonly string Padding = new('x', 600);

    [Fact]
    public void LongLine_EventNearTheStart()
        => Assert.Equal("Scan", JournalLine.ReadEventName(
            $$"""{"timestamp":"2026-01-01T00:00:00Z","event":"Scan","Notes":"{{Padding}}"}"""));

    [Fact]
    public void LongLine_EventAfterAHugeNestedValue()
        => Assert.Equal("Loadout", JournalLine.ReadEventName(
            $$"""{"timestamp":"x","Modules":[{"event":"Inner","Notes":"{{Padding}}"}],"event":"Loadout"}"""));

    [Theory]
    [InlineData(250)]
    [InlineData(244)]
    [InlineData(238)]
    public void LongLine_EventCutByThePrefix(int lead)
    {
        // The "event" name or its value straddles the end of the prefix
        var line = $$"""{"timestamp":"{{new string('t', lead)}}","event":"MultiSellExplorationData","Notes":"{{Padding}}"}""";

        Assert.Equal("MultiSellExplorationData", JournalLine.ReadEventName(line));
    }

    [Fact]
    public void LongLine_WithNonAsciiAndEscapes()
        => Assert.Equal("Rü\nk", JournalLine.ReadEventName(
            $$"""{"timestamp":"Ω☄🚀{{new string('é', 250)}}","event":"Rü\nk","Notes":"{{Padding}}"}"""));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LongLine_InvalidOrWithoutEvent_IsNull(bool invalid)
        => Assert.Null(JournalLine.ReadEventName(invalid
            ? $$"""{"timestamp":"x",,"event":"Scan","Notes":"{{Padding}}"}"""
            : $$"""{"timestamp":"x","Notes":"{{Padding}}"}"""));
}
