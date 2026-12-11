using ED.Assistant.Application.Navigation;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The pages' expand / collapse buttons are kept in expansion.json.</summary>
public sealed class ExpansionStateStoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-expansion-");
    private string FilePath => Path.Combine(_folder.FullName, "config", ExpansionStateStore.FileName);

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void UnknownKey_IsItsDefault()
    {
        var store = new ExpansionStateStore(FilePath);

        Assert.True(store.IsExpanded("journal/json", defaultValue: true));
        Assert.False(store.IsExpanded("exobiology/1/signal/2:x", defaultValue: false));
    }

    [Fact]
    public async Task ChangedButtons_AreReadBackByTheNextRun()
    {
        var store = new ExpansionStateStore(FilePath);

        store.SetExpanded("journal/json", false, defaultValue: true);
        store.SetExpanded("exobiology/1/planet/3", false, defaultValue: true);
        store.SetExpanded("exobiology/1/signal/3:aurasus", true, defaultValue: false);
        await store.Saving;

        var read = new ExpansionStateStore(FilePath);
        Assert.False(read.IsExpanded("journal/json", defaultValue: true));
        Assert.False(read.IsExpanded("exobiology/1/planet/3", defaultValue: true));
        Assert.True(read.IsExpanded("exobiology/1/signal/3:aurasus", defaultValue: false));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public async Task BackToTheDefault_LeavesNoEntry()
    {
        var store = new ExpansionStateStore(FilePath);
        store.SetExpanded("journal/json", false, defaultValue: true);
        store.SetExpanded("journal/json", true, defaultValue: true);
        await store.Saving;

        Assert.Empty(store.GetAll(string.Empty));
        Assert.Equal("{}", File.ReadAllText(FilePath));
    }

    [Fact]
    public async Task ManyClicks_OnlyTheLastStateReachesTheDisk()
    {
        var store = new ExpansionStateStore(FilePath);
        for (var i = 0; i < 50; i++)
            store.SetExpanded("system/1/body/2", i % 2 == 0, defaultValue: true);
        await store.Saving;

        // The last click (49, odd) closed the body
        Assert.False(new ExpansionStateStore(FilePath).IsExpanded("system/1/body/2", defaultValue: true));
    }

    [Fact]
    public async Task Forget_DropsThePrefix_ButKeepsTheKeptOne()
    {
        var store = new ExpansionStateStore(FilePath);
        store.SetExpanded("exobiology/1/planet/3", false, defaultValue: true);
        store.SetExpanded("exobiology/2/planet/3", false, defaultValue: true);
        store.SetExpanded("system/1/body/3", false, defaultValue: true);

        store.Forget("exobiology/", keepPrefix: "exobiology/2/");
        await store.Saving;

        var read = new ExpansionStateStore(FilePath);
        Assert.Equal(new[] { "exobiology/2/planet/3", "system/1/body/3" }, read.GetAll(string.Empty).Select(p => p.Key).Order());
        Assert.Equal(new[] { "exobiology/2/planet/3" }, read.GetAll("exobiology/").Select(p => p.Key));
    }

    [Fact]
    public void BrokenFile_IsEmpty_AndBlankKeysAreDropped()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{ not json");
        Assert.Empty(new ExpansionStateStore(FilePath).GetAll(string.Empty));

        File.WriteAllText(FilePath, """{ "": false, "  ": false, "journal/json": false }""");
        Assert.Equal(new[] { "journal/json" }, new ExpansionStateStore(FilePath).GetAll(string.Empty).Select(p => p.Key));
    }

    [Fact]
    public async Task SameState_IsNotWrittenAgain()
    {
        var store = new ExpansionStateStore(FilePath);
        store.SetExpanded("journal/json", false, defaultValue: true);
        await store.Saving;
        var written = File.GetLastWriteTimeUtc(FilePath);
        var saving = store.Saving;

        store.SetExpanded("journal/json", false, defaultValue: true);
        store.Forget("exobiology/");

        Assert.Same(saving, store.Saving);
        Assert.Equal(written, File.GetLastWriteTimeUtc(FilePath));
    }
}
