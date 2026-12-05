using ED.Assistant.Application.Navigation;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The sidebar's mode, open groups and favorites are kept in sidebar.json.</summary>
public sealed class SidebarStateStoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-sidebar-");
    private string FilePath => Path.Combine(_folder.FullName, "config", SidebarStateStore.FileName);

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task SavedState_IsReadBack_AndOnlyTheLastWriteReachesTheDisk()
    {
        var store = new SidebarStateStore(FilePath);
        Assert.Equal(new SidebarState(), store.Load());

        for (var i = 0; i < 20; i++)
            store.Save(new SidebarState(IsCollapsed: i % 2 == 0, ExpandedGroups: [$"group{i}"]));
        store.Save(new SidebarState(IsCollapsed: true, IsAccordionMode: true,
            ExpandedGroups: ["exploration"], Favorites: ["Exobiology", "System"]));
        await store.Saving;

        var read = new SidebarStateStore(FilePath).Load();
        Assert.True(read.IsCollapsed);
        Assert.True(read.IsAccordionMode);
        Assert.Equal(new[] { "exploration" }, read.ExpandedGroups);
        Assert.Equal(new[] { "Exobiology", "System" }, read.Favorites);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void MissingOrBrokenFile_IsTheDefault()
    {
        Assert.Equal(new SidebarState(), new SidebarStateStore(FilePath).Load());

        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{ not json");
        var state = new SidebarStateStore(FilePath).Load();

        Assert.False(state.IsCollapsed);
        Assert.Null(state.ExpandedGroups);
        Assert.Null(state.Favorites);
    }

    [Fact]
    public void HandEditedFile_LosesEmptyAndRepeatedKeys()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, """{ "Favorites": ["Ship", "", "Ship", "Combat", "  "], "ExpandedGroups": ["activities", "activities"] }""");

        var state = new SidebarStateStore(FilePath).Load();

        Assert.Equal(new[] { "Ship", "Combat" }, state.Favorites);
        Assert.Equal(new[] { "activities" }, state.ExpandedGroups);
    }

    [Fact]
    public async Task SameState_IsNotWrittenAgain()
    {
        var store = new SidebarStateStore(FilePath);
        var state = store.Load();

        store.Save(state);
        await store.Saving;

        Assert.False(File.Exists(FilePath));
    }
}
