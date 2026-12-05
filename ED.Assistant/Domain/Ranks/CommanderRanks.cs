using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Ranks;

/// <summary>The commander's ranks, in the order the Ranks page lists them.</summary>
public enum RankKind
{
	Combat,
	Trade,
	Explore,
	Soldier,
	Exobiologist,
	CQC,
	Federation,
	Empire
}

/// <summary>Standing with each superpower, -100 (hostile) to 100 (allied).</summary>
public sealed record SuperpowerReputation(double Empire, double Federation, double Alliance, double Independent);

/// <summary>
/// The commander's ranks (Rank, Promotion), the way to the next one (Progress) and the superpowers'
/// reputation (Reputation). Immutable: each change makes a new one, so journal state snapshots share it.
/// </summary>
public sealed class CommanderRanks
{
	public static readonly int KindCount = Enum.GetValues<RankKind>().Length;

	public static CommanderRanks Empty { get; } = new(null, null, null);

	private readonly int[]? _levels;
	private readonly int[]? _progress;

	private CommanderRanks(int[]? levels, int[]? progress, SuperpowerReputation? reputation)
	{
		_levels = levels;
		_progress = progress;
		Reputation = reputation;
	}

	public bool HasRanks => _levels is not null;

	public bool HasProgress => _progress is not null;

	public SuperpowerReputation? Reputation { get; }

	public int Level(RankKind kind) => _levels?[(int)kind] ?? 0;

	/// <summary>0…100 of the way to the next rank; null when the journal hasn't said.</summary>
	public int? Progress(RankKind kind) => _progress?[(int)kind];

	public CommanderRanks WithRanks(RankEvent e) =>
		new([e.Combat, e.Trade, e.Explore, e.Soldier, e.Exobiologist, e.CQC, e.Federation, e.Empire], _progress, Reputation);

	public CommanderRanks WithProgress(RankProgressEvent e) =>
		new(_levels, [Percent(e.Combat), Percent(e.Trade), Percent(e.Explore), Percent(e.Soldier),
			Percent(e.Exobiologist), Percent(e.CQC), Percent(e.Federation), Percent(e.Empire)], Reputation);

	/// <summary>The kinds that went up take the new rank and start again from 0%.</summary>
	public CommanderRanks WithPromotion(PromotionEvent e)
	{
		int?[] promoted = [e.Combat, e.Trade, e.Explore, e.Soldier, e.Exobiologist, e.CQC, e.Federation, e.Empire];
		if (promoted.All(p => p is null))
			return this;

		var levels = (int[])(_levels ?? new int[KindCount]).Clone();
		var progress = (int[]?)_progress?.Clone();
		for (var i = 0; i < KindCount; i++)
		{
			if (promoted[i] is not { } level)
				continue;
			levels[i] = Math.Max(0, level);
			if (progress is not null)
				progress[i] = 0;
		}
		return new CommanderRanks(levels, progress, Reputation);
	}

	public CommanderRanks WithReputation(ReputationEvent e) =>
		new(_levels, _progress, new SuperpowerReputation(Standing(e.Empire), Standing(e.Federation),
			Standing(e.Alliance), Standing(e.Independent)));

	/// <summary>The same ranks as a Rank event, for the dashboard (which shows the last one).</summary>
	public RankEvent ToRankEvent(DateTime timestamp) => new()
	{
		Event = RankEvent.EventName,
		Timestamp = timestamp,
		Combat = (ushort)Level(RankKind.Combat),
		Trade = (ushort)Level(RankKind.Trade),
		Explore = (ushort)Level(RankKind.Explore),
		Soldier = (ushort)Level(RankKind.Soldier),
		Exobiologist = (ushort)Level(RankKind.Exobiologist),
		CQC = (ushort)Level(RankKind.CQC),
		Federation = (ushort)Level(RankKind.Federation),
		Empire = (ushort)Level(RankKind.Empire)
	};

	private static int Percent(int? value) => Math.Clamp(value ?? 0, 0, 100);

	private static double Standing(double? value) =>
		value is { } v && double.IsFinite(v) ? Math.Clamp(v, -100, 100) : 0;
}
