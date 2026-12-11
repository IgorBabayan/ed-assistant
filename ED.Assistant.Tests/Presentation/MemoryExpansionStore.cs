using ED.Assistant.Application.Navigation;

namespace ED.Assistant.Tests.Presentation;

/// <summary><see cref="IExpansionStateStore"/> in memory: what a page saved, ready for the next page to read.</summary>
internal sealed class MemoryExpansionStore : IExpansionStateStore
{
    public Dictionary<string, bool> Keys { get; } = new(StringComparer.Ordinal);

    public bool IsExpanded(string key, bool defaultValue) => Keys.GetValueOrDefault(key, defaultValue);

    public void SetExpanded(string key, bool isExpanded, bool defaultValue)
    {
        if (isExpanded == defaultValue)
            Keys.Remove(key);
        else
            Keys[key] = isExpanded;
    }

    public IReadOnlyList<KeyValuePair<string, bool>> GetAll(string prefix)
        => [.. Keys.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))];

    public void Forget(string prefix, string? keepPrefix = null)
    {
        foreach (var key in Keys.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal) &&
                     (keepPrefix is null || !k.StartsWith(keepPrefix, StringComparison.Ordinal))).ToList())
            Keys.Remove(key);
    }
}
