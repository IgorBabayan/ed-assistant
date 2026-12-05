using System.Collections.Immutable;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Exploration;

/// <summary>One body's cartographic data carried and not sold yet.</summary>
/// <param name="Taken">When it was first scanned or mapped (journal time, UTC).</param>
/// <param name="System">The system's name, as the sale lists it; empty until the body's Scan is read.</param>
/// <param name="ScanValue">Sold as scanned; 0 until the body's Scan is read.</param>
/// <param name="MappedValue">Sold mapped; null for stars and belts, or until the body's Scan is read.</param>
/// <param name="IsMapped">Mapped with probes.</param>
public readonly record struct CarriedBody(DateTime Taken, string System, long ScanValue, long? MappedValue, bool IsMapped)
{
	/// <summary>What it sells for now.</summary>
	public long Value => IsMapped && MappedValue is { } mapped ? mapped : ScanValue;
}

/// <summary>
/// The cartographic data the commander carries: every body scanned or mapped and not sold yet,
/// with its estimated value (<see cref="BodyValues"/>). A sale drops the systems it lists, a death
/// drops everything. Bodies already sold are not counted again when scanned on a later visit, as
/// Universal Cartographics doesn't pay for them twice. Immutable: each change makes a new ledger,
/// so journal state snapshots share it. Each change costs O(log n); <see cref="Total"/> is kept.
/// </summary>
public sealed class ExplorationLedger
{
	public static ExplorationLedger Empty { get; } = new(
		ImmutableDictionary<(long, int), CarriedBody>.Empty, ImmutableHashSet<(long, int)>.Empty, 0);

	private readonly ImmutableDictionary<(long SystemAddress, int BodyId), CarriedBody> _carried;
	private readonly ImmutableHashSet<(long SystemAddress, int BodyId)> _sold;

	private ExplorationLedger(ImmutableDictionary<(long, int), CarriedBody> carried,
		ImmutableHashSet<(long, int)> sold, long total)
	{
		_carried = carried;
		_sold = sold;
		Total = total;
	}

	/// <summary>Credits all the data carried sells for (estimated).</summary>
	public long Total { get; }

	public int Count => _carried.Count;

	/// <summary>The bodies carried, in no particular order.</summary>
	public IEnumerable<CarriedBody> Bodies => _carried.Values;

	/// <summary>The body's data as carried, or null when none is.</summary>
	public CarriedBody? Find(long systemAddress, int bodyId) =>
		_carried.TryGetValue((systemAddress, bodyId), out var body) ? body : null;

	/// <summary>
	/// A body scanned (FSS, discovery scanner auto scan, or the scan written after mapping). Belts,
	/// rings and nav beacon data are worth nothing; a body carried already keeps its first time.
	/// </summary>
	public ExplorationLedger Scanned(ScanEvent scan)
	{
		if (string.Equals(scan.ScanType, "NavBeaconDetail", StringComparison.OrdinalIgnoreCase))
			return this;

		var key = (scan.SystemAddress, scan.BodyId);
		if (_sold.Contains(key) || BodyValues.Estimate(scan) is not { } estimate)
			return this;

		if (_carried.TryGetValue(key, out var carried))
		{
			// Known already: only a body mapped before its Scan was read gets its values now
			if (carried.ScanValue > 0)
				return this;
			return With(key, carried, carried with
			{
				System = scan.StarSystem,
				ScanValue = estimate.ScanValue,
				MappedValue = estimate.MappedValue
			});
		}

		return With(key, null, new CarriedBody(scan.Timestamp, scan.StarSystem, estimate.ScanValue,
			estimate.MappedValue, IsMapped: false));
	}

	/// <summary>A surface mapped with probes: the body sells for its mapped value.</summary>
	public ExplorationLedger Mapped(DateTime timestamp, long systemAddress, int bodyId)
	{
		var key = (systemAddress, bodyId);
		if (_sold.Contains(key))
			return this;

		if (_carried.TryGetValue(key, out var carried))
			return carried.IsMapped ? this : With(key, carried, carried with { IsMapped = true });

		// Mapped before its Scan was read: the Scan that follows fills in the values
		return With(key, null, new CarriedBody(timestamp, string.Empty, 0, null, IsMapped: true));
	}

	/// <summary>
	/// Data sold for <paramref name="systems"/> (names, case-insensitive). Null sells everything
	/// carried: a sale line that doesn't say which systems.
	/// </summary>
	public ExplorationLedger Sold(IReadOnlyCollection<string>? systems)
	{
		if (_carried.Count == 0 || systems is { Count: 0 })
			return this;

		var names = systems is null ? null : new HashSet<string>(systems, StringComparer.OrdinalIgnoreCase);
		var carried = _carried.ToBuilder();
		var sold = _sold.ToBuilder();
		var total = Total;
		foreach (var (key, body) in _carried)
		{
			if (names is not null && !names.Contains(body.System))
				continue;
			carried.Remove(key);
			sold.Add(key);
			total -= body.Value;
		}

		return carried.Count == _carried.Count ? this : new ExplorationLedger(carried.ToImmutable(), sold.ToImmutable(), total);
	}

	/// <summary>The commander died: the data carried is lost (and can be scanned again).</summary>
	public ExplorationLedger Lost() => _carried.Count == 0 ? this : new ExplorationLedger(_carried.Clear(), _sold, 0);

	/// <summary>
	/// The value carried that was taken in each session: one pass over the bodies.
	/// <paramref name="starts"/> are the sessions' logins, newest first; each session runs to the
	/// login after it (a body taken before the oldest login counts for none).
	/// </summary>
	public long[] ValueBySession(IReadOnlyList<DateTime> starts)
	{
		var values = new long[starts.Count];
		if (starts.Count == 0 || _carried.Count == 0)
			return values;

		foreach (var body in _carried.Values)
		{
			// The newest login at or before the body: binary search on the descending starts
			int low = 0, high = starts.Count - 1, found = -1;
			while (low <= high)
			{
				var middle = (low + high) >>> 1;
				if (starts[middle] <= body.Taken)
				{
					found = middle;
					high = middle - 1;
				}
				else
				{
					low = middle + 1;
				}
			}

			if (found >= 0)
				values[found] += body.Value;
		}

		return values;
	}

	private ExplorationLedger With((long, int) key, CarriedBody? before, CarriedBody after) =>
		new(_carried.SetItem(key, after), _sold, Total - (before?.Value ?? 0) + after.Value);
}
