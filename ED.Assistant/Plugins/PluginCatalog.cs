namespace ED.Assistant.Plugins;

public enum PluginLoadStatus
{
    Disabled,
    Loaded,
    Failed
}

public sealed class InstalledPlugin(PluginDescriptor descriptor)
{
    public PluginDescriptor Descriptor { get; } = descriptor;

    /// <summary>Whether it runs right now (see <see cref="IPluginRuntime"/>).</summary>
    public PluginLoadStatus Status { get; internal set; } = PluginLoadStatus.Disabled;

    public string? Error { get; internal set; }

    /// <summary>Removal was requested but has to finish on the next start (its folder was locked).</summary>
    public bool IsRemovalPending { get; internal set; }

    /// <summary>
    /// Version of an installed update that replaces this one on the next start, or null. Updates are swapped in at
    /// once; this is only for one whose folder was locked by another program.
    /// </summary>
    public string? PendingVersion { get; internal set; }

    public bool IsUpdatePending => PendingVersion is not null;
}

public interface IPluginCatalog
{
    /// <summary>Folder plugins are installed into.</summary>
    string Root { get; }

    IReadOnlyList<InstalledPlugin> Installed { get; }
}

internal sealed class PluginCatalog : IPluginCatalog
{
    private readonly List<InstalledPlugin> _installed;

    public string Root { get; }
    public IReadOnlyList<InstalledPlugin> Installed => _installed;

    private PluginCatalog(string root)
    {
        Root = root;
        _installed = PluginLoader.Discover(root).Select(d => new InstalledPlugin(d)).ToList();
    }

    /// <summary>Called after an addon has been removed from disk.</summary>
    internal void Forget(InstalledPlugin plugin) => _installed.Remove(plugin);

    /// <summary>The installed plugin with this key (folder name), or null.</summary>
    internal InstalledPlugin? Find(string key) =>
        _installed.FirstOrDefault(p => string.Equals(p.Descriptor.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>Called after a plugin has been installed (or replaced on disk while not loaded).</summary>
    internal void AddOrReplace(InstalledPlugin plugin)
    {
        var index = _installed.FindIndex(p =>
            string.Equals(p.Descriptor.Key, plugin.Descriptor.Key, StringComparison.OrdinalIgnoreCase));

        if (index >= 0)
        {
            _installed[index] = plugin;
            return;
        }

        // Same order as Discover, so the list doesn't reshuffle after a restart
        index = _installed.FindIndex(p =>
            StringComparer.OrdinalIgnoreCase.Compare(IOPath.GetFileName(p.Descriptor.Directory),
                IOPath.GetFileName(plugin.Descriptor.Directory)) > 0);
        _installed.Insert(index < 0 ? _installed.Count : index, plugin);
    }

    public static PluginCatalog Create(string root) => new(root);

    /// <summary>Records what the runtime did with the plugin <paramref name="key"/>.</summary>
    internal void SetStatus(string key, PluginLoadStatus status, string? error = null)
    {
        if (Find(key) is not { } plugin)
            return;

        plugin.Status = status;
        plugin.Error = status == PluginLoadStatus.Failed ? error : null;
    }
}
