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
}
