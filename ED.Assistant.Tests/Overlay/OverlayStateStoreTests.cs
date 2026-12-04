using ED.Assistant.Application.Overlay;

namespace ED.Assistant.Tests.Overlay;

/// <summary>The overlay's place, opacity and open state are kept in overlay.json.</summary>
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
