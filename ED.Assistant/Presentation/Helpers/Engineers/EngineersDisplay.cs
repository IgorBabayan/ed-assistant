using System.Globalization;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Enums;
using ED.Assistant.Domain.Ranks;
using ED.Assistant.Extensions;

namespace ED.Assistant.Presentation.Helpers.Engineers;

/// <summary>One rank with the way to the next.</summary>
/// <param name="Percent">0…100 to the next rank; 100 at the top rank.</param>
public sealed record RankRow(string Name, string Level, double Percent, string PercentText, bool IsTop);

/// <summary>Standing with one superpower.</summary>
/// <param name="Percent">The -100…100 standing as 0…100, for a bar.</param>
public sealed record ReputationRow(string Superpower, string Standing, string Value, double Percent, bool IsHostile, bool IsAllied);

/// <summary>One engineer of the table.</summary>
/// <param name="Planned">The goals of the Engineering page this engineer crafts: "Frame shift drive G5 +1 more".</param>
public sealed record EngineerRow(
	string Name,
	string StarSystem,
	string Base,
	string Status,
	bool IsUnlocked,
	bool IsBarred,
	string Grade,
	double GradePercent,
	bool HasGrade,
	string Planned,
	bool IsPlanned);

/// <summary>The Engineers &amp; ranks page, ready to bind.</summary>
public sealed record EngineersDisplay
{
	public static EngineersDisplay Empty { get; } = new();

	public IReadOnlyList<RankRow> Ranks { get; init; } = [];
	public bool HasRanks { get; init; }

	public IReadOnlyList<ReputationRow> Reputation { get; init; } = [];
	public bool HasReputation { get; init; }

	public IReadOnlyList<EngineerRow> ShipEngineers { get; init; } = [];
	public IReadOnlyList<EngineerRow> OnFootEngineers { get; init; } = [];

	/// <summary>An EngineerProgress line was read: the statuses are the game's.</summary>
	public bool HasEngineers { get; init; }

	/// <summary>"12 of 25".</summary>
	public string ShipUnlocked { get; init; } = "—";
	public string OnFootUnlocked { get; init; } = "—";

	/// <summary>"2 of 5 ready": goals of the Engineering page an unlocked engineer crafts now.</summary>
	public string PlanReady { get; init; } = "—";

	/// <summary>"Combat: Elite" or the like, the rank closest to its top.</summary>
	public string TopRank { get; init; } = "—";

	/// <summary>Elite ranks run to Elite V (13); the superpower navy ranks to 14.</summary>
	internal static int MaxLevel(RankKind kind) => kind switch
	{
		RankKind.Federation or RankKind.Empire => 14,
		_ => 13
	};

	internal static string KindName(RankKind kind) => kind switch
	{
		RankKind.Explore => "Exploration",
		RankKind.Soldier => "Mercenary",
		RankKind.Exobiologist => "Exobiology",
		_ => kind.ToString()
	};

	internal static string LevelName(RankKind kind, int level) => kind switch
	{
		RankKind.Combat => ((CombatRankEnum)level).GetDisplayName(),
		RankKind.Trade => ((TradeRankEnum)level).GetDisplayName(),
		RankKind.Explore => ((ExploreRankEnum)level).GetDisplayName(),
		RankKind.Soldier => ((SoldierRankEnum)level).GetDisplayName(),
		RankKind.Exobiologist => ((ExobiologistRankEnum)level).GetDisplayName(),
		RankKind.CQC => ((CQCRankEnum)level).GetDisplayName(),
		RankKind.Federation => ((FederationRankEnum)level).GetDisplayName(),
		_ => ((EmpireRankEnum)level).GetDisplayName()
	};

	/// <summary>The game's reputation bands: hostile, unfriendly, neutral, cordial, friendly, allied.</summary>
	internal static string StandingName(double value) => value switch
	{
		< -90 => "Hostile",
		< -35 => "Unfriendly",
		< 4 => "Neutral",
		< 35 => "Cordial",
		< 90 => "Friendly",
		_ => "Allied"
	};

	public static EngineersDisplay From(CommanderRanks ranks, EngineerRoster roster, IReadOnlyList<EngineeringGoal> plan)
	{
		var rankRows = ranks.HasRanks ? BuildRanks(ranks) : [];
		var top = rankRows
			.Select((row, index) => (row, ratio: (double)ranks.Level((RankKind)index) / MaxLevel((RankKind)index)))
			.OrderByDescending(r => r.ratio)
			.Select(r => $"{r.row.Name}: {r.row.Level}")
			.FirstOrDefault();

		var ship = BuildEngineers(EngineerKind.Ship, roster, plan);
		var onFoot = BuildEngineers(EngineerKind.OnFoot, roster, plan);
		var ready = plan.Count(goal => EngineerAdvisor.For(goal, roster).IsReady);

		return new EngineersDisplay
		{
			Ranks = rankRows,
			HasRanks = rankRows.Count > 0,
			TopRank = top ?? "—",
			Reputation = ranks.Reputation is { } reputation ? BuildReputation(reputation) : [],
			HasReputation = ranks.Reputation is not null,
			ShipEngineers = ship,
			OnFootEngineers = onFoot,
			HasEngineers = roster.IsKnown,
			ShipUnlocked = roster.IsKnown ? Of(ship.Count(e => e.IsUnlocked), ship.Length) : "—",
			OnFootUnlocked = roster.IsKnown ? Of(onFoot.Count(e => e.IsUnlocked), onFoot.Length) : "—",
			PlanReady = plan.Count == 0 ? "—" : $"{Of(ready, plan.Count)} ready"
		};
	}

	private static List<RankRow> BuildRanks(CommanderRanks ranks)
	{
		var rows = new List<RankRow>(CommanderRanks.KindCount);
		foreach (var kind in Enum.GetValues<RankKind>())
		{
			var level = ranks.Level(kind);
			var isTop = level >= MaxLevel(kind);
			var percent = isTop ? 100 : ranks.Progress(kind) ?? 0;
			rows.Add(new RankRow(KindName(kind), LevelName(kind, level), percent,
				isTop ? "Top" : ranks.Progress(kind) is { } p ? p.ToString(CultureInfo.InvariantCulture) + "%" : "—",
				isTop));
		}
		return rows;
	}

	private static ReputationRow[] BuildReputation(SuperpowerReputation reputation) =>
	[
		ReputationOf("Empire", reputation.Empire),
		ReputationOf("Federation", reputation.Federation),
		ReputationOf("Alliance", reputation.Alliance),
		ReputationOf("Independent", reputation.Independent)
	];

	private static ReputationRow ReputationOf(string superpower, double value)
	{
		var standing = StandingName(value);
		return new ReputationRow(superpower, standing, value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture),
			(value + 100) / 2, standing == "Hostile" || standing == "Unfriendly", standing == "Allied");
	}

	/// <summary>Unlocked first (highest grade first), then the ones met, then the rest; barred last. By name within each.</summary>
	private static EngineerRow[] BuildEngineers(EngineerKind kind, EngineerRoster roster, IReadOnlyList<EngineeringGoal> plan) =>
	[
		.. EngineerCatalog.Engineers
			.Where(e => e.Kind == kind)
			.Select(e => (engineer: e, standing: roster.Find(e.Name)))
			.OrderBy(x => Order(x.standing))
			.ThenByDescending(x => x.standing?.Grade ?? 0)
			.ThenBy(x => x.engineer.Name, StringComparer.Ordinal)
			.Select(x => Row(x.engineer, x.standing, plan))
	];

	private static int Order(EngineerStanding? standing) => standing?.Access switch
	{
		EngineerAccess.Unlocked => 0,
		EngineerAccess.Acquainted => 1,
		EngineerAccess.Invited => 2,
		EngineerAccess.Known => 3,
		null => 4,
		_ => 5 // barred
	};

	private static EngineerRow Row(Engineer engineer, EngineerStanding? standing, IReadOnlyList<EngineeringGoal> plan)
	{
		var unlocked = standing?.IsUnlocked == true;
		var grade = unlocked && standing!.Grade is { } g ? g : 0;
		var gradeText = grade switch
		{
			0 => string.Empty,
			>= 5 => "Grade 5",
			_ => standing!.GradeProgress is { } p
				? $"Grade {grade.ToString(CultureInfo.InvariantCulture)} · {p.ToString(CultureInfo.InvariantCulture)}%"
				: $"Grade {grade.ToString(CultureInfo.InvariantCulture)}"
		};
		var planned = Planned(engineer, plan);

		return new EngineerRow(
			engineer.Name,
			engineer.StarSystem,
			engineer.Base,
			standing?.Access.ToString() ?? "Not met",
			unlocked,
			standing?.Access == EngineerAccess.Barred,
			gradeText,
			grade >= 5 ? 100 : standing?.GradeProgress ?? 0,
			grade > 0,
			planned,
			planned.Length > 0);
	}

	/// <summary>
	/// The goals this engineer crafts, unlocked or not: "Frame shift drive G5, Thrusters G3 +1 more".
	/// A blueprint counts at the highest grade the plan takes it to (its lower grades are on the way).
	/// </summary>
	private static string Planned(Engineer engineer, IReadOnlyList<EngineeringGoal> plan)
	{
		if (engineer.Kind != EngineerKind.Ship || plan.Count == 0)
			return string.Empty;

		var goals = new List<string>();
		foreach (var goal in plan
			         .GroupBy(g => (g.Module, g.Blueprint, g.Experimental))
			         .Select(group => group.MaxBy(g => g.Grade)!))
		{
			var grade = goal.Experimental is null ? Math.Max(1, goal.Grade) : 1;
			var engineers = goal.Experimental is null
				? EngineerCatalog.For(goal.Module, goal.Blueprint)
				: EngineerAdvisor.OfModule(goal.Module);
			if (!engineers.Any(e => e.Engineer == engineer.Name && e.MaxGrade >= grade))
				continue;

			goals.Add(goal.Experimental is null
				? $"{goal.Module} G{grade.ToString(CultureInfo.InvariantCulture)}"
				: $"{goal.Module} experimental");
		}
		goals = [.. goals.Distinct(StringComparer.Ordinal)];

		const int shown = 2;
		return goals.Count <= shown
			? string.Join(", ", goals)
			: $"{string.Join(", ", goals.Take(shown))} +{(goals.Count - shown).ToString(CultureInfo.InvariantCulture)} more";
	}

	private static string Of(int count, int total) =>
		$"{count.ToString(CultureInfo.InvariantCulture)} of {total.ToString(CultureInfo.InvariantCulture)}";
}
