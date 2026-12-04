using System.Globalization;
using System.Text.RegularExpressions;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Missions;

/// <summary>An active mission.</summary>
/// <param name="Name">"Deliver 12 units of Gold"; from the symbol when only the login list knew it.</param>
/// <param name="Expiry">UTC; null for missions that don't expire.</param>
/// <param name="IsRedirected">The goal is done: hand it in at the (new) destination.</param>
public sealed record Mission(
	long Id,
	string Name,
	string Faction,
	string DestinationSystem,
	string DestinationStation,
	DateTime? Expiry,
	long Reward,
	bool IsRedirected = false,
	bool IsWing = false)
{
	/// <summary>Time left at <paramref name="now"/> (UTC); zero once expired, null when it doesn't expire.</summary>
	public TimeSpan? TimeLeft(DateTime now) => Expiry is { } expiry
		? expiry > now ? expiry - now : TimeSpan.Zero
		: null;

	public bool IsExpired(DateTime now) => Expiry is { } expiry && expiry <= now;

	/// <summary>"Sol / Abraham Lincoln", "Sol", or empty.</summary>
	public string Destination => string.IsNullOrWhiteSpace(DestinationStation)
		? DestinationSystem
		: string.IsNullOrWhiteSpace(DestinationSystem) ? DestinationStation : $"{DestinationSystem} / {DestinationStation}";
}

/// <summary>
/// The commander's active missions: added when accepted, removed when completed, failed or
/// abandoned, and set straight by the Missions list written at every login. Immutable: each change
/// makes a new log, so journal state snapshots share it without copying.
/// </summary>
public sealed partial class MissionLog
{
	public static MissionLog Empty { get; } = new([], 0, 0);

	private MissionLog(Mission[] missions, int completed, long earnings)
	{
		Missions = missions;
		Completed = completed;
		Earnings = earnings;
	}

	/// <summary>Soonest expiry first; missions that don't expire last.</summary>
	public IReadOnlyList<Mission> Missions { get; }

	/// <summary>Missions handed in while the app read the journals.</summary>
	public int Completed { get; }

	/// <summary>Credits from those missions.</summary>
	public long Earnings { get; }

	public int Count => Missions.Count;

	public long TotalReward => Missions.Sum(m => m.Reward);

	/// <summary>The mission that expires next, at <paramref name="now"/>; expired ones are skipped.</summary>
	public Mission? NextToExpire(DateTime now) => Missions.FirstOrDefault(m => m.Expiry is { } expiry && expiry > now);

	public MissionLog Accept(MissionAcceptedEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		var mission = new Mission(
			e.MissionId,
			NameOf(e),
			e.Faction?.Trim() ?? string.Empty,
			e.DestinationSystem?.Trim() ?? string.Empty,
			(string.IsNullOrWhiteSpace(e.DestinationStation) ? e.DestinationSettlement : e.DestinationStation)?.Trim() ?? string.Empty,
			e.Expiry,
			e.Reward ?? 0,
			IsWing: e.Wing);

		return With(Missions.Where(m => m.Id != e.MissionId).Append(mission), Completed, Earnings);
	}

	/// <summary>Completed: counted with its reward; failed or abandoned: only removed.</summary>
	public MissionLog End(MissionEndedEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		var completed = string.Equals(e.Event, MissionEndedEvent.CompletedEventName, StringComparison.OrdinalIgnoreCase);
		var known = Missions.Any(m => m.Id == e.MissionId);
		if (!known && !completed)
			return this;

		return With(Missions.Where(m => m.Id != e.MissionId),
			completed ? Completed + 1 : Completed,
			completed ? Earnings + Math.Max(0, e.Reward ?? 0) : Earnings);
	}

	public MissionLog Redirect(MissionRedirectedEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		if (Missions.FirstOrDefault(m => m.Id == e.MissionId) is not { } mission)
			return this;

		var redirected = mission with
		{
			DestinationSystem = e.NewDestinationSystem?.Trim() ?? mission.DestinationSystem,
			DestinationStation = e.NewDestinationStation?.Trim() ?? string.Empty,
			IsRedirected = true
		};
		return With(Missions.Select(m => m.Id == e.MissionId ? redirected : m), Completed, Earnings);
	}

	/// <summary>
	/// The login list is the truth: missions it doesn't name are gone (handed in, failed, or out of the
	/// journals read), and missions accepted before the journals read are added with what it says.
	/// </summary>
	public MissionLog Reconcile(MissionsEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		var known = Missions.ToDictionary(m => m.Id);
		var missions = new List<Mission>(e.Active?.Count ?? 0);
		foreach (var active in e.Active ?? [])
		{
			if (known.TryGetValue(active.MissionId, out var mission))
			{
				missions.Add(mission);
				continue;
			}

			missions.Add(new Mission(
				active.MissionId,
				ReadableSymbol(active.Name),
				string.Empty,
				string.Empty,
				string.Empty,
				active.Expires > 0 ? e.Timestamp.AddSeconds(active.Expires) : null,
				0));
		}

		return With(missions, Completed, Earnings);
	}

	/// <summary>A new login session: the counters start again, the missions stay.</summary>
	public MissionLog ResetCounters() => Completed == 0 && Earnings == 0 ? this : new MissionLog([.. Missions], 0, 0);

	private static MissionLog With(IEnumerable<Mission> missions, int completed, long earnings)
	{
		var sorted = missions.ToArray();
		Array.Sort(sorted, (a, b) => (a.Expiry ?? DateTime.MaxValue).CompareTo(b.Expiry ?? DateTime.MaxValue));
		return new MissionLog(sorted, completed, earnings);
	}

	private static string NameOf(MissionAcceptedEvent e) =>
		!string.IsNullOrWhiteSpace(e.LocalisedName) ? e.LocalisedName.Trim() : ReadableSymbol(e.Name);

	[GeneratedRegex(@"^Mission_|_name$|_(?:Expansion|Boom|Bust|CivilUnrest|CivilWar|Election|Famine|Lockdown|Outbreak|PirateAttack|Retreat|War|Investment|NaturalDisaster|Blockade|Terrorism|InfrastructureFailure|CivilLiberty|Drought|Riot|Plural|Planet|Wing|Inst|MB|BS|TW|OnFoot|Stealth)(?=_|$)",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
	private static partial Regex SymbolNoise();

	/// <summary>"Mission_Courier_Boom_name" → "Courier"; "Mission_Delivery_Wing_name" → "Delivery".</summary>
	internal static string ReadableSymbol(string? symbol)
	{
		if (string.IsNullOrWhiteSpace(symbol))
			return "Mission";

		var words = SymbolNoise().Replace(symbol.Trim(), string.Empty).Replace('_', ' ').Trim();
		return words.Length == 0
			? "Mission"
			: CultureInfo.InvariantCulture.TextInfo.ToTitleCase(words.ToLowerInvariant());
	}
}
