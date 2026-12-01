using ED.Assistant.Application.Favorites;

namespace ED.Assistant.Tests.Favorites;

public sealed class FavoritesStoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-favorites-");

    private string FilePath => Path.Combine(_folder.FullName, "config", FavoritesStore.FileName);

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Empty_WhenThereIsNoFile()
    {
        var store = new FavoritesStore(FilePath);

        Assert.False(store.Contains("material:antimony"));
    }

    [Fact]
    public async Task Set_IsSavedAndReadBack()
    {
        var store = new FavoritesStore(FilePath);

        store.Set("material:antimony", true);
        store.Set("ship-locker:graphene", true);
        store.Set("ship-locker:graphene", false);
        await store.Saving;

        Assert.True(store.Contains("material:antimony"));
        Assert.False(store.Contains("ship-locker:graphene"));

        var reloaded = new FavoritesStore(FilePath);
        Assert.True(reloaded.Contains("material:antimony"));
        Assert.False(reloaded.Contains("ship-locker:graphene"));
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public async Task Set_WithoutChange_DoesNotWrite()
    {
        var store = new FavoritesStore(FilePath);

        store.Set("material:carbon", false);
        await store.Saving;

        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void BrokenFile_StartsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, "{ not json");

        var store = new FavoritesStore(FilePath);

        Assert.False(store.Contains("material:carbon"));
    }

    [Fact]
    public void Set_RejectsEmptyKeys()
        => Assert.ThrowsAny<ArgumentException>(() => new FavoritesStore(FilePath).Set(" ", true));
}
