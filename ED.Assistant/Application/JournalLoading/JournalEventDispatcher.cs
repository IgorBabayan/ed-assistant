using ED.Assistant.Presentation.Converters;
using System.Text.Json;

namespace ED.Assistant.Application.JournalLoading;

internal sealed class JournalEventDispatcher : IJournalEventDispatcher
{
	// One shared instance: System.Text.Json caches type metadata per options object,
	// so creating options per batch rebuilt that cache on every watcher tick.
	private static readonly JsonSerializerOptions DefaultOptions = CreateDefaultOptions();

	private readonly JsonSerializerOptions _jsonOptions;
	private readonly Dictionary<string, List<IEventSubscription>> _subscriptions = new(StringComparer.OrdinalIgnoreCase);
	private readonly List<Action<IJournalEvent>> _anySubscriptions = [];

	private interface IEventSubscription
	{
		/// <summary>The event type the line is read as: subscriptions of one type share one read.</summary>
		Type EventType { get; }

		/// <summary>The line as <see cref="EventType"/>; null when it isn't valid JSON for it.</summary>
		IJournalEvent? Read(string line);

		/// <summary>Runs the handler; false when the line's data broke it (as a bad line would).</summary>
		bool Handle(IJournalEvent journalEvent);
	}

	private sealed class EventSubscription<TEvent> : IEventSubscription
		where TEvent : IJournalEvent
	{
		private readonly Action<TEvent> _handler;
		private readonly JsonSerializerOptions _jsonOptions;

		public EventSubscription(Action<TEvent> handler, JsonSerializerOptions jsonOptions)
		{
			_handler = handler;
			_jsonOptions = jsonOptions;
		}

		public Type EventType => typeof(TEvent);

		public IJournalEvent? Read(string line)
		{
			try
			{
				return JsonSerializer.Deserialize<TEvent>(line, _jsonOptions);
			}
			catch (JsonException)
			{
				return null;
			}
		}

		public bool Handle(IJournalEvent journalEvent)
		{
			try
			{
				_handler((TEvent)journalEvent);
				return true;
			}
			catch (JsonException)
			{
				return false;
			}
		}
	}

	/// <param name="jsonOptions">
	/// Optional custom options. They are used as-is (not modified), so they must already
	/// contain every converter the journal events need.
	/// </param>
	public JournalEventDispatcher(JsonSerializerOptions? jsonOptions = null)
		=> _jsonOptions = jsonOptions ?? DefaultOptions;

	public void OnAny(Action<IJournalEvent> handler) => _anySubscriptions.Add(handler);

	/// <summary>The event names something listens to (case-insensitive).</summary>
	public IReadOnlySet<string> EventNames => new HashSet<string>(_subscriptions.Keys, StringComparer.OrdinalIgnoreCase);

	public void On<TEvent>(string eventName, Action<TEvent> handler)
		where TEvent : IJournalEvent
	{
		if (!_subscriptions.TryGetValue(eventName, out var list))
			_subscriptions[eventName] = list = [];

		list.Add(new EventSubscription<TEvent>(handler, _jsonOptions));
	}

	public async Task DispatchAsync(IAsyncEnumerable<string> lines, CancellationToken cancellationToken = default)
	{
		await foreach (var line in lines.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			// Read the event name once and look it up, instead of scanning
			// the whole line once per subscription.
			var eventName = JournalLine.ReadEventName(line);
			if (eventName is null || !_subscriptions.TryGetValue(eventName, out var subscriptions))
				continue;

			Dispatch(line, subscriptions);
		}
	}

	/// <summary>
	/// One line to every subscription of its event. The line is read once per event type, not once
	/// per subscription (Died, RedeemVoucher and MissionCompleted each have two), and the
	/// any-event handlers see it once.
	/// </summary>
	private void Dispatch(string line, List<IEventSubscription> subscriptions)
	{
		IJournalEvent? handled = null;

		if (subscriptions.Count == 1)
		{
			var only = subscriptions[0];
			if (only.Read(line) is { } journalEvent && only.Handle(journalEvent))
				handled = journalEvent;
		}
		else
		{
			// Few subscriptions per event: a linear look-back beats a dictionary
			var read = new IJournalEvent?[subscriptions.Count];
			for (var i = 0; i < subscriptions.Count; i++)
			{
				var subscription = subscriptions[i];
				var shared = -1;
				for (var j = 0; j < i; j++)
				{
					if (subscriptions[j].EventType == subscription.EventType)
					{
						shared = j;
						break;
					}
				}

				var journalEvent = read[i] = shared >= 0 ? read[shared] : subscription.Read(line);
				if (journalEvent is not null && subscription.Handle(journalEvent))
					handled ??= journalEvent;
			}
		}

		if (handled is null)
			return;
		foreach (var anyHandler in _anySubscriptions)
			anyHandler(handled);
	}

	private static JsonSerializerOptions CreateDefaultOptions()
	{
		var options = new JsonSerializerOptions
		{
			PropertyNameCaseInsensitive = true
		};

		options.Converters.Add(new ParentConverter());
		return options;
	}
}