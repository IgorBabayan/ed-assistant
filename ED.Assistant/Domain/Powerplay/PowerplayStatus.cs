using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Powerplay;

/// <summary>Who holds the current system, and how firmly.</summary>
/// <param name="ControlProgress">0…1 for a held system; null when the journal didn't say.</param>
/// <param name="Conflict">Unoccupied or contested systems: each power's progress, most first.</param>
public sealed record SystemPower(
	string SystemName,
	string? ControllingPower,
	IReadOnlyList<string> Powers,
	string? State,
	double? ControlProgress,
	long Reinforcement,
	long Undermining,
	IReadOnlyList<(string Power, double Progress)> Conflict)
{
	/// <summary>A system no power is present in, or Powerplay data the journal didn't have.</summary>
	public bool HasPowerplay => ControllingPower is not null || Powers.Count > 0 || Conflict.Count > 0;

	public static SystemPower From(SystemPowerplayEvent e, string? systemName) => new(
		systemName?.Trim() ?? string.Empty,
		string.IsNullOrWhiteSpace(e.ControllingPower) ? null : e.ControllingPower.Trim(),
		[.. (e.Powers ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim())],
		string.IsNullOrWhiteSpace(e.PowerplayState) ? null : e.PowerplayState.Trim(),
		e.ControlProgress is { } progress && double.IsFinite(progress) ? Math.Max(0, progress) : null,
		Math.Max(0, e.Reinforcement ?? 0),
		Math.Max(0, e.Undermining ?? 0),
		[.. (e.ConflictProgress ?? [])
			.Where(c => !string.IsNullOrWhiteSpace(c.Power))
			.Select(c => (c.Power!.Trim(), Math.Clamp(c.Progress, 0, 1)))
			.OrderByDescending(c => c.Item2)]);
}

/// <summary>
/// The commander's Powerplay: the power pledged to, rank and merits (with this session's share),
/// and the current system's Powerplay state. Immutable: each change makes a new record, so journal
/// state snapshots share it.
/// </summary>
public sealed record PowerplayStatus
{
	public static PowerplayStatus Empty { get; } = new();

	/// <summary>Null while not pledged.</summary>
	public string? Power { get; init; }
	public int Rank { get; init; }
	public long Merits { get; init; }

	/// <summary>Merits gained since the last login.</summary>
	public long SessionMerits { get; init; }

	/// <summary>Salary paid since the last login.</summary>
	public long SessionSalary { get; init; }

	/// <summary>Time pledged at <see cref="PledgedAt"/>.</summary>
	public TimeSpan? Pledged { get; init; }

	/// <summary>When <see cref="Pledged"/> was read (UTC): the pledge grows from there.</summary>
	public DateTime? PledgedAt { get; init; }

	/// <summary>The current system; null before a jump or location with it.</summary>
	public SystemPower? System { get; init; }

	public bool IsPledged => Power is not null;

	/// <summary>Merits a rank needs (Powerplay 2.0): 2,000 for rank 2 up to 15,000 for rank 5, then 8,000 more per rank.</summary>
	public static long MeritsForRank(int rank) => rank switch
	{
		<= 1 => 0,
		2 => 2_000,
		3 => 5_000,
		4 => 9_000,
		5 => 15_000,
		_ => 15_000 + (rank - 5) * 8_000L
	};

	/// <summary>Merits still needed for the next rank; null while not pledged.</summary>
	public long? MeritsToNextRank => IsPledged ? Math.Max(0, MeritsForRank(Rank + 1) - Merits) : null;

	/// <summary>0…100 of the way from this rank to the next.</summary>
	public double RankProgress
	{
		get
		{
			var from = MeritsForRank(Rank);
			var to = MeritsForRank(Rank + 1);
			return to > from ? Math.Clamp(100.0 * (Merits - from) / (to - from), 0, 100) : 0;
		}
	}

	/// <summary>Time pledged at <paramref name="now"/>.</summary>
	public TimeSpan? PledgedAtTime(DateTime now) => Pledged is { } pledged && PledgedAt is { } at && now > at
		? pledged + (now - at)
		: Pledged;

	/// <summary>The login's Powerplay event: the pledge as the game has it.</summary>
	public PowerplayStatus WithStatus(PowerplayEvent e) => this with
	{
		Power = Name(e.Power),
		Rank = e.Rank ?? Rank,
		Merits = e.Merits ?? Merits,
		Pledged = e.TimePledged is { } seconds ? TimeSpan.FromSeconds(Math.Max(0, seconds)) : Pledged,
		PledgedAt = e.TimePledged is not null ? e.Timestamp : PledgedAt
	};

	public PowerplayStatus WithMerits(PowerplayEvent e) => this with
	{
		Power = Name(e.Power) ?? Power,
		Merits = e.TotalMerits ?? Merits + Math.Max(0, e.MeritsGained ?? 0),
		SessionMerits = SessionMerits + Math.Max(0, e.MeritsGained ?? 0)
	};

	public PowerplayStatus WithRank(PowerplayEvent e) => this with { Power = Name(e.Power) ?? Power, Rank = e.Rank ?? Rank };

	/// <summary>A new pledge starts at rank 1 with no merits.</summary>
	public PowerplayStatus WithJoin(string? power, DateTime when) => this with
	{
		Power = Name(power),
		Rank = 1,
		Merits = 0,
		Pledged = TimeSpan.Zero,
		PledgedAt = when
	};

	public PowerplayStatus WithLeave() => Empty with { System = System, SessionSalary = SessionSalary };

	public PowerplayStatus WithSalary(long amount) => this with { SessionSalary = SessionSalary + Math.Max(0, amount) };

	public PowerplayStatus WithSystem(SystemPowerplayEvent e, string? systemName) => this with { System = SystemPower.From(e, systemName) };

	/// <summary>A new login: the session counters start again.</summary>
	public PowerplayStatus ResetSession() =>
		SessionMerits == 0 && SessionSalary == 0 ? this : this with { SessionMerits = 0, SessionSalary = 0 };

	private static string? Name(string? power) => string.IsNullOrWhiteSpace(power) ? null : power.Trim();
}
