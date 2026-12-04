namespace ED.Assistant.Application.Plugins;

/// <summary>Hands the lines the journal watcher read to plugins (<see cref="ED.Assistant.Plugins.IPluginHost.JournalLinesRead"/>).</summary>
internal interface IPluginJournalPublisher
{
	/// <summary>False when no plugin listens: the watcher then skips building the batch.</summary>
	bool HasLineSubscribers { get; }

	/// <summary>Complete lines from <paramref name="startPosition"/> to <paramref name="endPosition"/> of a journal file.</summary>
	void PublishLines(string fileName, long startPosition, long endPosition, IReadOnlyList<string> lines);
}
