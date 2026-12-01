using ED.Assistant.Application.Favorites;
using ED.Assistant.Application.JournalLoading;
using ED.Assistant.Application.State;
using Microsoft.Extensions.Caching.Memory;

namespace ED.Assistant.Tests.Inventory;

internal sealed class FakeFavorites : IFavoritesStore
{
    public HashSet<string> Keys { get; } = new(StringComparer.Ordinal);

    public bool Contains(string key) => Keys.Contains(key);

    public void Set(string key, bool isFavorite)
    {
        if (isFavorite)
            Keys.Add(key);
        else
            Keys.Remove(key);
    }
}

internal sealed class NoopLoader : IJournalLoaderService
{
    public Task LoadLastLogsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

/// <summary>What a page view model needs besides its own services.</summary>
internal static class PageServices
{
    public static IJournalStateStore StateStore() => new JournalStateStore();

    public static IMemoryCache Cache() => new MemoryCache(new MemoryCacheOptions());
}
