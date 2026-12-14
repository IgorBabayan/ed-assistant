using Avalonia;
using ED.Assistant.Application.Overlay;

namespace ED.Assistant.Tests.Overlay;

/// <summary>The overlay's place, opacity, pin and open state are kept in overlay.json.</summary>
public sealed class OverlayStateStoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-overlay-");
    private string FilePath => Path.Combine(_folder.FullName, OverlayStateStore.FileName);

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task SavedState_IsReadBack_AndOnlyTheLastWriteReachesTheDisk()
    {
        var store = new OverlayStateStore(FilePath);
        Assert.Equal(new OverlayState(), store.Load());

        // A drag saves every step
        for (var x = 0; x < 50; x++)
            store.Save(new OverlayState(true, x, 200, 0.75));
        await store.Saving;

        Assert.Equal(new OverlayState(true, 49, 200, 0.75), new OverlayStateStore(FilePath).Load());
    }

    [Fact]
    public void MissingOrBrokenFile_IsTheDefault()
    {
        Assert.Equal(new OverlayState(), new OverlayStateStore(FilePath).Load());

        File.WriteAllText(FilePath, "{ not json");
        var state = new OverlayStateStore(FilePath).Load();

        Assert.False(state.IsOpen);
        Assert.False(state.HasPosition);
        Assert.Equal(OverlayState.DefaultOpacity, state.Opacity);
    }

    [Fact]
    public async Task AFileWithTheRetiredPin_StillLoads_AndLosesItOnTheNextSave()
    {
        File.WriteAllText(FilePath, """{ "IsOpen": true, "X": 10, "Y": 20, "Opacity": 0.75, "IsPinned": false }""");
        var store = new OverlayStateStore(FilePath);
        Assert.Equal(new OverlayState(IsOpen: true, X: 10, Y: 20, Opacity: 0.75), store.Load());

        store.Save(store.Load() with { X = 30 });
        await store.Saving;

        Assert.DoesNotContain("IsPinned", File.ReadAllText(FilePath));
        Assert.Equal(30, new OverlayStateStore(FilePath).Load().X);
    }

    [Fact]
    public void Placement_TopLeftForThePopup_CenterForTheOverlay_AndAMonitorThatIsGone()
    {
        // Taskbar on the left: the working area starts at x 48
        var primary = new PixelRect(48, 0, 1872, 1040);
        Assert.Equal(new PixelPoint(48, 0), OverlayPlacement.TopLeft(primary));
        // 400 × 300 DIPs at 150 %: 600 × 450 pixels
        Assert.Equal(new PixelPoint(48 + (1872 - 600) / 2, (1040 - 450) / 2), OverlayPlacement.Center(primary, new Size(400, 300), 1.5));

        var screens = new[] { new PixelRect(0, 0, 1920, 1080), new PixelRect(1920, 0, 2560, 1440) };
        Assert.False(OverlayPlacement.IsOffScreen(new PixelPoint(2000, 100), screens));
        Assert.True(OverlayPlacement.IsOffScreen(new PixelPoint(5000, 100), screens));
        Assert.True(OverlayPlacement.IsOffScreen(new PixelPoint(10, 10), []));
    }

    [Fact]
    public async Task ExplorationPopup_HasItsOwnFile()
    {
        var popupPath = Path.Combine(_folder.FullName, ExplorationOverlayStateStore.FileName);
        var popup = new ExplorationOverlayStateStore(popupPath);
        popup.Save(new OverlayState(true, 5, 6));
        await popup.Saving;

        Assert.NotEqual(OverlayStateStore.FileName, ExplorationOverlayStateStore.FileName);
        Assert.Equal(new OverlayState(true, 5, 6), new ExplorationOverlayStateStore(popupPath).Load());
        Assert.False(File.Exists(FilePath));
    }

    [Theory]
    [InlineData(0.05, 0.4)]
    [InlineData(3, 1)]
    public void Opacity_StaysVisible(double saved, double read)
    {
        File.WriteAllText(FilePath, $$"""{ "IsOpen": true, "Opacity": {{saved.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }""");

        Assert.Equal(read, new OverlayStateStore(FilePath).Load().Opacity);
    }

    [Theory]
    [InlineData(1.0, 0.9)]
    [InlineData(0.9, 0.75)]
    [InlineData(0.75, 0.6)]
    [InlineData(0.6, 1.0)]
    [InlineData(0.5, 1.0)]
    public void OpacityButton_StepsDownThenBack(double current, double next)
        => Assert.Equal(next, new OverlayState(Opacity: current).NextOpacity());
}
