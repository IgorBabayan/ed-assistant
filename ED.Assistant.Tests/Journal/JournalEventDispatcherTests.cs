using ED.Assistant.Application.JournalLoading;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Tests.Journal;

public class JournalEventDispatcherTests
{
    private const string ScanLine =
        """{"timestamp":"2026-01-01T10:00:00Z","event":"Scan","BodyID":3,"BodyName":"Sol 3","SystemAddress":10,"Parents":[{"Planet":2},{"Star":0}]}""";

    private const string JumpLine =
        """{"timestamp":"2026-01-01T10:01:00Z","event":"FSDJump","StarSystem":"Sol","SystemAddress":10,"JumpDist":4.2}""";

    [Fact]
    public async Task DispatchAsync_RoutesEventsToTheirHandlers()
    {
        var dispatcher = new JournalEventDispatcher();
        var scans = new List<ScanEvent>();
        var jumps = new List<FSDJumpEvent>();
        dispatcher.On<ScanEvent>(ScanEvent.EventName, scans.Add);
        dispatcher.On<FSDJumpEvent>(FSDJumpEvent.EventName, jumps.Add);

        await dispatcher.DispatchAsync(TestLines.From(ScanLine, JumpLine, ScanLine));

        Assert.Equal(2, scans.Count);
        var jump = Assert.Single(jumps);
        Assert.Equal("Sol", jump.StarSystem);
        Assert.Equal(10, jump.SystemAddress);
        Assert.Equal(new DateTime(2026, 1, 1, 10, 1, 0, DateTimeKind.Utc), jump.Timestamp.ToUniversalTime());
    }

    [Fact]
    public async Task DispatchAsync_UsesParentConverterByDefault()
    {
        var dispatcher = new JournalEventDispatcher();
        ScanEvent? scan = null;
        dispatcher.On<ScanEvent>(ScanEvent.EventName, e => scan = e);

        await dispatcher.DispatchAsync(TestLines.From(ScanLine));

        Assert.NotNull(scan);
        Assert.Equal(3, scan.BodyId);
        Assert.Collection(scan.Parents!,
            p => { Assert.Equal("Planet", p.Type); Assert.Equal(2, p.BodyId); },
            p => { Assert.Equal("Star", p.Type); Assert.Equal(0, p.BodyId); });
    }

    [Fact]
    public async Task DispatchAsync_MatchesEventNamesCaseInsensitively()
    {
        var dispatcher = new JournalEventDispatcher();
        var count = 0;
        dispatcher.On<ScanEvent>("scan", _ => count++);

        await dispatcher.DispatchAsync(TestLines.From(ScanLine));

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task DispatchAsync_SkipsUnknownBlankAndBrokenLines()
    {
        var dispatcher = new JournalEventDispatcher();
        var handled = new List<IJournalEvent>();
        var any = new List<IJournalEvent>();
        dispatcher.On<ScanEvent>(ScanEvent.EventName, handled.Add);
        dispatcher.OnAny(any.Add);

        await dispatcher.DispatchAsync(TestLines.From(
            "",
            "garbage",
            """{"timestamp":"2026-01-01T10:00:00Z","event":"Music","MusicTrack":"x"}""",
            // Known event, payload of the wrong type: must be swallowed, not thrown
            """{"timestamp":"2026-01-01T10:00:00Z","event":"Scan","BodyID":"not a number"}""",
            ScanLine));

        Assert.Single(handled);
        Assert.Single(any);
    }

    [Fact]
    public async Task DispatchAsync_InvokesOnAnyOncePerLine_WhateverTheSubscriptions()
    {
        var dispatcher = new JournalEventDispatcher();
        var first = 0;
        var second = 0;
        var any = new List<IJournalEvent>();
        dispatcher.On<ScanEvent>(ScanEvent.EventName, _ => first++);
        dispatcher.On<ScanEvent>(ScanEvent.EventName, _ => second++);
        dispatcher.OnAny(any.Add);

        await dispatcher.DispatchAsync(TestLines.From(ScanLine));

        Assert.Equal(1, first);
        Assert.Equal(1, second);
        // One line is one event: two handlers must not add it twice to the recent events
        Assert.IsType<ScanEvent>(Assert.Single(any));
    }

    [Fact]
    public async Task DispatchAsync_StopsWhenCancelled()
    {
        var dispatcher = new JournalEventDispatcher();
        var count = 0;
        using var cts = new CancellationTokenSource();
        dispatcher.On<ScanEvent>(ScanEvent.EventName, _ =>
        {
            count++;
            cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            dispatcher.DispatchAsync(TestLines.Cancellable([ScanLine, ScanLine, ScanLine]), cts.Token));

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task DispatchAsync_SubscriptionsOfOneType_ShareOneRead_AndAnyHandlersSeeTheLineOnce()
    {
        var dispatcher = new JournalEventDispatcher();
        var first = new List<ScanEvent>();
        var second = new List<ScanEvent>();
        var any = new List<IJournalEvent>();
        dispatcher.OnAny(any.Add);
        dispatcher.On<ScanEvent>(ScanEvent.EventName, first.Add);
        dispatcher.On<ScanEvent>(ScanEvent.EventName, second.Add);

        await dispatcher.DispatchAsync(TestLines.From(ScanLine));

        // Read once: both handlers get the same object
        Assert.Same(Assert.Single(first), Assert.Single(second));
        Assert.Same(first[0], Assert.Single(any));
    }

    [Fact]
    public async Task DispatchAsync_SubscriptionsOfDifferentTypes_EachGetTheirOwnRead()
    {
        var dispatcher = new JournalEventDispatcher();
        ScanEvent? scan = null;
        FSDJumpEvent? asJump = null;
        var any = 0;
        dispatcher.OnAny(_ => any++);
        dispatcher.On<ScanEvent>(ScanEvent.EventName, e => scan = e);
        dispatcher.On<FSDJumpEvent>(ScanEvent.EventName, e => asJump = e);
        dispatcher.On<ScanEvent>(ScanEvent.EventName, e => Assert.Same(scan, e));

        await dispatcher.DispatchAsync(TestLines.From(ScanLine));

        Assert.NotNull(scan);
        Assert.NotNull(asJump);
        Assert.Equal(1, any);
    }

    [Fact]
    public async Task DispatchAsync_AHandlerBrokenByTheLine_DoesntStopTheOthers()
    {
        var dispatcher = new JournalEventDispatcher();
        var handled = 0;
        var any = 0;
        dispatcher.OnAny(_ => any++);
        dispatcher.On<ScanEvent>(ScanEvent.EventName, _ => throw new System.Text.Json.JsonException("bad data"));
        dispatcher.On<ScanEvent>(ScanEvent.EventName, _ => handled++);

        await dispatcher.DispatchAsync(TestLines.From(ScanLine, "{not json", ScanLine));

        Assert.Equal(2, handled);
        Assert.Equal(2, any);
    }
}
