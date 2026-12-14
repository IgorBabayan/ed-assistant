using ED.Assistant.Extensions;

namespace ED.Assistant.Tests.Presentation;

public sealed class DialogOwnerTests
{
    private sealed class FakeWindow(string name, bool visible = true, FakeWindow? owner = null)
    {
        public string Name { get; } = name;
        public bool IsVisible { get; } = visible;
        public FakeWindow? Owner { get; } = owner;
        public override string ToString() => Name;
    }

    private static FakeWindow? Pick(FakeWindow? main, params FakeWindow[] windows) =>
        Utils.PickDialogOwner(windows, main, static w => w.IsVisible, static w => w.Owner);

    [Fact]
    public void OnlyMainWindow_IsTheOwner()
    {
        var main = new FakeWindow("main");
        Assert.Same(main, Pick(main, main));
    }

    [Fact]
    public void OverlayOpenedAfterMain_IsSkipped()
    {
        var main = new FakeWindow("main");
        var overlay = new FakeWindow("overlay");
        var exploration = new FakeWindow("exploration overlay");
        Assert.Same(main, Pick(main, main, overlay, exploration));
    }

    [Fact]
    public void OpenDialog_OwnsTheNextDialog_EvenWithAnOverlayOnTop()
    {
        var main = new FakeWindow("main");
        var settings = new FakeWindow("settings", owner: main);
        var overlay = new FakeWindow("overlay");
        Assert.Same(settings, Pick(main, main, settings, overlay));
    }

    [Fact]
    public void HiddenDialog_IsSkipped()
    {
        var main = new FakeWindow("main");
        var hidden = new FakeWindow("hidden dialog", visible: false, owner: main);
        Assert.Same(main, Pick(main, main, hidden));
    }

    [Fact]
    public void NoCandidate_ReturnsNull()
    {
        var main = new FakeWindow("main", visible: false);
        Assert.Null(Pick(main, main, new FakeWindow("overlay")));
    }
}
