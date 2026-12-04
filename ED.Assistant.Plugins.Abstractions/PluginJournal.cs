using System.Text.Json;

namespace ED.Assistant.Plugins;

/// <summary>
/// One journal line the host read, with its event name already read by the host, so a plugin
/// can pick the events it wants without scanning or parsing every line.
/// </summary>
public sealed class PluginJournalEntry
{
    // One shared instance: System.Text.Json caches type metadata per options object
    internal static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public PluginJournalEntry(string eventName, string line)
    {
        Event = eventName;
        Line = line;
    }

    /// <summary>The journal's "event" value, such as "FSDJump" or "Scan".</summary>
    public string Event { get; }

    /// <summary>The raw JSON line.</summary>
    public string Line { get; }

    public bool Is(string eventName) => string.Equals(Event, eventName, StringComparison.Ordinal);

    /// <summary>
    /// The line as the plugin's own type (property names match case-insensitively); default
    /// when the line isn't valid JSON for it. Parse only the events you need.
    /// </summary>
    public T? Deserialize<T>()
    {
        try
        {
            return JsonSerializer.Deserialize<T>(Line, JsonOptions);
        }
        catch (JsonException)
        {
            return default;
        }
    }
}

/// <summary>
/// New complete lines the host read from one journal file in one go: bytes
/// <see cref="StartPosition"/> to <see cref="EndPosition"/> of <see cref="FileName"/>. Batches of
/// a file follow each other without gaps while the host watches it, so a plugin that saves
/// <c>(FileName, EndPosition)</c> can tell whether it missed lines.
/// </summary>
public sealed record PluginJournalBatch(
    string FileName,
    long StartPosition,
    long EndPosition,
    IReadOnlyList<PluginJournalEntry> Entries);

public static class PluginJournalExtensions
{
    /// <summary>
    /// Calls <paramref name="handler"/> with every live journal event named
    /// <paramref name="eventName"/>, deserialized into <typeparamref name="T"/>. Other events are
    /// never parsed. Runs on the journal watcher's thread: keep it short. Dispose to unsubscribe.
    /// </summary>
    public static IDisposable OnJournalEvent<T>(this IPluginHost host, string eventName, Action<T> handler)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentException.ThrowIfNullOrEmpty(eventName);
        ArgumentNullException.ThrowIfNull(handler);

        return new JournalEventSubscription<T>(host, eventName, handler);
    }

    private sealed class JournalEventSubscription<T> : IDisposable where T : class
    {
        private readonly IPluginHost _host;
        private readonly string _eventName;
        private readonly Action<T> _handler;
        private int _disposed;

        public JournalEventSubscription(IPluginHost host, string eventName, Action<T> handler)
        {
            _host = host;
            _eventName = eventName;
            _handler = handler;
            _host.JournalLinesRead += OnLinesRead;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                _host.JournalLinesRead -= OnLinesRead;
        }

        private void OnLinesRead(object? sender, PluginJournalBatch batch)
        {
            foreach (var entry in batch.Entries)
            {
                if (entry.Is(_eventName) && entry.Deserialize<T>() is { } journalEvent)
                    _handler(journalEvent);
            }
        }
    }
}
