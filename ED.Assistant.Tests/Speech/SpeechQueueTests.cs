using ED.Assistant.Application.Speech;
using ED.Assistant.Plugins;

namespace ED.Assistant.Tests.Speech;

public sealed class SpeechQueueTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Enqueue_EmptyText_IsIgnored(string? text)
    {
        var queue = new SpeechQueue();

        Assert.False(queue.Enqueue(text, SpeechPriority.Normal));
        Assert.Equal(0, queue.Count);
    }

    [Fact]
    public void TryDequeue_ReturnsHighestPriorityFirst_ThenOldestFirst()
    {
        var queue = new SpeechQueue();
        queue.Enqueue("low", SpeechPriority.Low);
        queue.Enqueue("normal 1", SpeechPriority.Normal);
        queue.Enqueue("high", SpeechPriority.High);
        queue.Enqueue("normal 2", SpeechPriority.Normal);

        Assert.Equal(new[] { "high", "normal 1", "normal 2", "low" }, DrainTexts(queue));
    }

    [Fact]
    public void Enqueue_TrimsText()
    {
        var queue = new SpeechQueue();
        queue.Enqueue("  Sample logged  ", SpeechPriority.Normal);

        Assert.True(queue.TryDequeue(out var item));
        Assert.Equal("Sample logged", item.Text);
    }

    [Fact]
    public void Enqueue_Duplicate_IsMergedAndKeepsTheHigherPriority()
    {
        var queue = new SpeechQueue();
        queue.Enqueue("first", SpeechPriority.Normal);
        queue.Enqueue("Undiscovered system", SpeechPriority.Low);

        Assert.False(queue.Enqueue("undiscovered SYSTEM", SpeechPriority.High));
        Assert.Equal(2, queue.Count);

        Assert.True(queue.TryDequeue(out var item));
        Assert.Equal(new SpeechItem("Undiscovered system", SpeechPriority.High), item);
    }

    [Fact]
    public void Enqueue_Duplicate_DoesNotLowerPriority()
    {
        var queue = new SpeechQueue();
        queue.Enqueue("alert", SpeechPriority.High);
        queue.Enqueue("alert", SpeechPriority.Low);

        Assert.True(queue.TryDequeue(out var item));
        Assert.Equal(SpeechPriority.High, item.Priority);
    }

    [Fact]
    public void Enqueue_WhenFull_DropsOldestOfTheLeastImportant()
    {
        var queue = new SpeechQueue(capacity: 3);
        queue.Enqueue("normal", SpeechPriority.Normal);
        queue.Enqueue("low 1", SpeechPriority.Low);
        queue.Enqueue("low 2", SpeechPriority.Low);

        Assert.True(queue.Enqueue("new", SpeechPriority.Normal));

        Assert.Equal(new[] { "normal", "new", "low 2" }, DrainTexts(queue));
    }

    [Fact]
    public void Enqueue_WhenFullOfMoreImportantItems_RejectsLessImportant()
    {
        var queue = new SpeechQueue(capacity: 2);
        queue.Enqueue("a", SpeechPriority.High);
        queue.Enqueue("b", SpeechPriority.Normal);

        Assert.False(queue.Enqueue("c", SpeechPriority.Low));
        Assert.Equal(new[] { "a", "b" }, DrainTexts(queue));
    }

    [Fact]
    public void Clear_EmptiesTheQueue()
    {
        var queue = new SpeechQueue();
        queue.Enqueue("a", SpeechPriority.Normal);
        queue.Enqueue("b", SpeechPriority.High);

        queue.Clear();

        Assert.Equal(0, queue.Count);
        Assert.False(queue.TryDequeue(out _));
    }

    [Fact]
    public void Constructor_RejectsZeroCapacity()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new SpeechQueue(0));

    private static List<string> DrainTexts(SpeechQueue queue)
    {
        var texts = new List<string>();
        while (queue.TryDequeue(out var item))
            texts.Add(item.Text);

        return texts;
    }
}
