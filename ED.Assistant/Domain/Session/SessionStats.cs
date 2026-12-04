namespace ED.Assistant.Domain.Session;

/// <summary>
/// What the commander did since the last game login (LoadGame). Immutable: each change makes a
/// new record, so journal state snapshots share it without copying.
/// </summary>
/// <param name="Start">The login (journal time, UTC).</param>
/// <param name="End">The game's Shutdown, or null while the session is still going.</param>
public sealed record SessionStats(DateTime Start, DateTime? End = null)
{
	/// <summary>Earnings per hour are shown only after this long: a few minutes say nothing.</summary>
	public static readonly TimeSpan MinimumForRate = TimeSpan.FromMinutes(5);

	public int Jumps { get; init; }

	/// <summary>Light years jumped.</summary>
	public double Distance { get; init; }

	/// <summary>Bodies scanned (FSS, auto scan, discovery scanner): each once per visit to its system.</summary>
	public int BodiesScanned { get; init; }

	/// <summary>Surfaces mapped with probes.</summary>
	public int BodiesMapped { get; init; }

	/// <summary>Species completed (third sample).</summary>
	public int SpeciesAnalysed { get; init; }

	public long ExplorationEarnings { get; init; }
	public long OrganicEarnings { get; init; }

	/// <summary>Mission rewards handed in.</summary>
	public long MissionEarnings { get; init; }

	/// <summary>Bounty vouchers and combat bonds redeemed.</summary>
	public long CombatEarnings { get; init; }

	/// <summary>Market sales minus what the goods cost; mined goods cost nothing. Can be negative.</summary>
	public long TradeEarnings { get; init; }

	public int Deaths { get; init; }

	public long Earnings => ExplorationEarnings + OrganicEarnings + MissionEarnings + CombatEarnings + TradeEarnings;

	/// <summary>Time played: to the Shutdown, or to <paramref name="now"/> while the game runs.</summary>
	public TimeSpan Duration(DateTime now)
	{
		var end = End ?? now;
		return end > Start ? end - Start : TimeSpan.Zero;
	}

	/// <summary>
	/// Credits earned per hour of play; null in the first minutes. <paramref name="collected"/> adds
	/// what was collected this session and is not sold yet (organic samples carried).
	/// </summary>
	public double? CreditsPerHour(DateTime now, decimal collected = 0)
	{
		var duration = Duration(now);
		return duration < MinimumForRate ? null : (Earnings + (double)collected) / duration.TotalHours;
	}
}
