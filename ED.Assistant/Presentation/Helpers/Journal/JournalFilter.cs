using ED.Assistant.Presentation.ViewModels.Journal;

namespace ED.Assistant.Presentation.Helpers.Journal;

/// <summary>
/// What the Journal table shows: search terms, group chip, event type and time range.
/// The time range counts back from the newest line, so old journals can be browsed the same way.
/// </summary>
public sealed class JournalFilter
{
	public const string AllEvents = "All events";

	public const string AllTime = "All time";
	public const string Last15Minutes = "Last 15 minutes";
	public const string LastHour = "Last hour";
	public const string Last24Hours = "Last 24 hours";

	public const string NewestFirst = "Newest first";
	public const string OldestFirst = "Oldest first";

	public static IReadOnlyList<string> TimeRanges { get; } = [AllTime, Last15Minutes, LastHour, Last24Hours];

	public static IReadOnlyList<string> Sorts { get; } = [NewestFirst, OldestFirst];

	public static readonly JournalFilter Empty = new(null, JournalCategories.All, AllEvents, AllTime, null);

	private readonly string[] _terms;
	private readonly string _category;
	private readonly string _eventName;
	private readonly DateTime? _since;

	/// <param name="search">
	/// Space-separated terms, all must appear in the raw line or the summary (case-insensitive):
	/// "Scan Earthlike" finds lines with both words.
	/// </param>
	/// <param name="newest">Time of the newest line: the time range counts back from it.</param>
	public JournalFilter(string? search, string? category, string? eventName, string? timeRange, DateTime? newest)
	{
		_terms = string.IsNullOrWhiteSpace(search)
			? []
			: search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		_category = string.IsNullOrEmpty(category) ? JournalCategories.All : category;
		_eventName = string.IsNullOrEmpty(eventName) ? AllEvents : eventName;

		var window = timeRange switch
		{
			Last15Minutes => TimeSpan.FromMinutes(15),
			LastHour => TimeSpan.FromHours(1),
			Last24Hours => TimeSpan.FromHours(24),
			_ => (TimeSpan?)null
		};
		_since = window is { } span && newest is { } latest ? latest - span : null;
	}

	public bool IsEmpty => _terms.Length == 0 && _category == JournalCategories.All && _eventName == AllEvents && _since is null;

	/// <summary>Everything but the group: the chips count what the other filters leave.</summary>
	public bool IsMatchIgnoringCategory(JournalEntryViewModel entry) =>
		(_eventName == AllEvents || string.Equals(entry.EventName, _eventName, StringComparison.OrdinalIgnoreCase)) &&
		(_since is not { } since || entry.Timestamp is { } time && time >= since) &&
		_terms.All(term => entry.RawLine.Contains(term, StringComparison.OrdinalIgnoreCase) ||
		                   entry.Summary.Contains(term, StringComparison.OrdinalIgnoreCase));

	/// <summary>Only the group chip.</summary>
	public bool IsCategoryMatch(JournalEntryViewModel entry) =>
		_category == JournalCategories.All || entry.Category == _category;

	public bool IsMatch(JournalEntryViewModel entry) => IsCategoryMatch(entry) && IsMatchIgnoringCategory(entry);
}
