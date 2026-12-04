namespace ED.Assistant.Plugins;

/// <summary>Host services a plugin can take from DI.</summary>
public interface IPluginHost
{
    /// <summary>The journal folder the host reads: the one from settings, or the platform default.</summary>
    Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Raised on a background thread whenever the host has read journal lines
    /// (startup load, manual reload, or the auto-watcher). Fires whether or not a
    /// plugin page is on screen.
    /// </summary>
    event EventHandler? JournalChanged;

    /// <summary>
    /// The new lines themselves, each with its event name, as the auto-watcher reads them; raised
    /// before the matching <see cref="JournalChanged"/>. Lets a plugin follow the journal without
    /// reading the files again. Runs on the watcher's thread: keep handlers short (queue the
    /// work). For typed events see <see cref="PluginJournalExtensions.OnJournalEvent{T}"/>.
    /// </summary>
    event EventHandler<PluginJournalBatch>? JournalLinesRead;
}
