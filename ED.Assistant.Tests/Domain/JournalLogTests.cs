using ED.Assistant.Domain.Events;

namespace ED.Assistant.Tests.Domain;

public class JournalLogTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_RejectsNonPositiveCapacity(int capacity)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new JournalLog(capacity));

    [Fact]
    public void GetSince_ReturnsEntriesAfterSequence_OldestFirst()
    {
        var log = new JournalLog(10);
        log.Append("a");
        log.Append("b");
        log.Append("c");

        Assert.Equal(new[] { "a", "b", "c" }, log.GetSince(0).Select(e => e.RawLine));
        Assert.Equal(new[] { 1L, 2L, 3L }, log.GetSince(0).Select(e => e.Sequence));
        Assert.Equal(new[] { "c" }, log.GetSince(2).Select(e => e.RawLine));
        Assert.Empty(log.GetSince(3));
        Assert.Empty(log.GetSince(100));
    }

    [Fact]
    public void GetSince_OnEmptyLog_ReturnsEmpty()
        => Assert.Empty(new JournalLog().GetSince(0));

    [Fact]
    public void Append_BeyondCapacity_DropsOldestAndKeepsSequenceGrowing()
    {
        var log = new JournalLog(3);
        foreach (var line in new[] { "1", "2", "3", "4", "5" })
            log.Append(line);

        Assert.Equal(new[] { "3", "4", "5" }, log.GetSince(0).Select(e => e.RawLine));
        // A reader that is behind the retained window gets everything still retained
        Assert.Equal(new[] { "3", "4", "5" }, log.GetSince(1).Select(e => e.RawLine));
        Assert.Equal(new[] { "5" }, log.GetSince(4).Select(e => e.RawLine));
        Assert.Equal(5L, log.GetSince(4).Single().Sequence);
    }

    [Fact]
    public async Task Append_IsThreadSafe()
    {
        var log = new JournalLog(100_000);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 1_000; i++)
                log.Append("line");
        })));

        var entries = log.GetSince(0);
        Assert.Equal(8_000, entries.Count);
        Assert.Equal(Enumerable.Range(1, 8_000).Select(i => (long)i), entries.Select(e => e.Sequence));
    }
}
