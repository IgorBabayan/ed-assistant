using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Status;

namespace ED.Assistant.Tests.Overlay;

/// <summary>The overlays let the mouse through to the game while the FSS or the surface scanner is open.</summary>
public sealed class OverlayClickThroughTests
{
    private sealed class FakeStatus : IStatusWatchService
    {
        public GameStatus? Current { get; set; }
        public event EventHandler<GameStatus>? StatusChanged;
        public int Listeners => StatusChanged?.GetInvocationList().Length ?? 0;
        public void Publish(int guiFocus, uint flags = 0)
        {
            var status = new GameStatus(default, flags, 0, null, null, null, null, GuiFocus: guiFocus);
            Current = status;
            StatusChanged?.Invoke(this, status);
        }
        public Task StartAsync(string journalFolder, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public void Dispose() { }
    }

    private static GameStatus Focus(int guiFocus) => new(default, 0, 0, null, null, null, null, GuiFocus: guiFocus);

    [Theory]
    [InlineData(GameStatus.FssFocus, true)]
    [InlineData(GameStatus.SurfaceScannerFocus, true)]
    [InlineData(0, false)]        // flying
    [InlineData(6, false)]        // galaxy map
    [InlineData(7, false)]        // system map
    public void OnlyTheScanners_LetTheMouseThrough(int guiFocus, bool expected) =>
        Assert.Equal(expected, OverlayClickThrough.IsScanning(Focus(guiFocus)));

    [Fact]
    public void NoStatusYet_TakesTheMouse() => Assert.False(OverlayClickThrough.IsScanning(null));

    [Fact]
    public void FollowsStatus_OnlyWhileAnOverlayListens_AndRaisesOnlyOnAChange()
    {
        var status = new FakeStatus();
        var clickThrough = new OverlayClickThrough(status);
        Assert.Equal(0, status.Listeners);   // no overlay open: Status.json isn't followed

        var changes = 0;
        EventHandler handler = (_, _) => changes++;
        clickThrough.Changed += handler;
        Assert.Equal(1, status.Listeners);

        status.Publish(GameStatus.FssFocus);
        Assert.True(clickThrough.IsActive);
        // Status.json rewritten while the FSS stays open: no new event
        for (var i = 0; i < 5; i++)
            status.Publish(GameStatus.FssFocus, flags: (uint)i);
        status.Publish(GameStatus.SurfaceScannerFocus);
        Assert.Equal(1, changes);

        status.Publish(0);
        Assert.False(clickThrough.IsActive);
        Assert.Equal(2, changes);

        clickThrough.Changed -= handler;
        Assert.Equal(0, status.Listeners);
    }

    [Fact]
    public void AnOverlayOpenedInTheFss_StartsClickThrough()
    {
        var status = new FakeStatus { Current = Focus(GameStatus.FssFocus) };
        var clickThrough = new OverlayClickThrough(status);

        clickThrough.Changed += (_, _) => { };

        Assert.True(clickThrough.IsActive);
    }

    [Fact]
    public void WindowStyle_AddsAndRemovesTheClickThroughFlags()
    {
        const long visible = 0x00040000;   // some other extended style, kept
        var on = WindowClickThrough.Style(visible, clickThrough: true, keepLayered: false);
        Assert.Equal(visible | WindowClickThrough.WsExTransparent | WindowClickThrough.WsExLayered, on);

        Assert.Equal(visible, WindowClickThrough.Style(on, clickThrough: false, keepLayered: false));
        // A window that was layered before stays layered
        Assert.Equal(visible | WindowClickThrough.WsExLayered, WindowClickThrough.Style(on, clickThrough: false, keepLayered: true));
    }
}
