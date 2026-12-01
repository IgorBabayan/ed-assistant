using ED.Assistant.Plugins;

namespace ED.Assistant.Application.Speech;

internal readonly record struct SpeechItem(string Text, SpeechPriority Priority);

/// <summary>
/// Pending announcements: highest priority first, oldest first within a priority.
/// Bounded, so a burst of journal events can't build up minutes of stale speech;
/// a text already waiting is not queued twice. Not thread-safe: <see cref="SpeechService"/> locks around it.
/// </summary>
internal sealed class SpeechQueue
{
	public const int DefaultCapacity = 8;

	private readonly List<SpeechItem> _items;
	private readonly int _capacity;

	public SpeechQueue(int capacity = DefaultCapacity)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
		_capacity = capacity;
		_items = new List<SpeechItem>(capacity);
	}

	public int Count => _items.Count;

	/// <summary>
	/// False when nothing new was queued: empty text, a duplicate (whose priority is raised instead),
	/// or a full queue holding only more important items.
	/// When full, the oldest of the least important items is dropped to make room.
	/// </summary>
	public bool Enqueue(string? text, SpeechPriority priority)
	{
		var normalized = Normalize(text);
		if (normalized.Length == 0)
			return false;

		var existing = _items.FindIndex(i => string.Equals(i.Text, normalized, StringComparison.OrdinalIgnoreCase));
		if (existing >= 0)
		{
			if (_items[existing].Priority < priority)
				_items[existing] = _items[existing] with { Priority = priority };
			return false;
		}

		if (_items.Count >= _capacity)
		{
			var victim = -1;
			for (var i = 0; i < _items.Count; i++)
			{
				if (_items[i].Priority <= priority && (victim < 0 || _items[i].Priority < _items[victim].Priority))
					victim = i;
			}

			if (victim < 0)
				return false;

			_items.RemoveAt(victim);
		}

		_items.Add(new SpeechItem(normalized, priority));
		return true;
	}

	public bool TryDequeue(out SpeechItem item)
	{
		var best = -1;
		for (var i = 0; i < _items.Count; i++)
		{
			if (best < 0 || _items[i].Priority > _items[best].Priority)
				best = i;
		}

		if (best < 0)
		{
			item = default;
			return false;
		}

		item = _items[best];
		_items.RemoveAt(best);
		return true;
	}

	public void Clear() => _items.Clear();

	internal static string Normalize(string? text) => text?.Trim() ?? string.Empty;
}
