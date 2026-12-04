using System.Globalization;
using ED.Assistant.Domain.Session;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.Helpers.Dashboard;

namespace ED.Assistant.Presentation.Helpers.History;

/// <summary>One session of the history table.</summary>
/// <param name="When">Local login time, "Fri 4 Dec 18:30"; "Now" for the session being played.</param>
/// <param name="RateShare">0…100: this session's credits per hour against the best one, for the bar.</param>
public sealed record SessionRow(
	DateTime Start,
	string When,
	string Duration,
	string Travel,
	string Earned,
	string Rate,
	double RateShare,
	string Exploration,
	string Organic,
	string Missions,
	string Combat,
	string Trade,
	bool IsCurrent);

/// <summary>One activity's share of everything earned.</summary>
/// <param name="Share">0…100 of the total earned.</param>
public sealed record ActivityRow(string Name, string Total, double Share, string ShareText);

/// <summary>The Sessions page, ready to bind.</summary>
public sealed record SessionHistoryDisplay
{
	public static SessionHistoryDisplay Empty { get; } = new();

	public IReadOnlyList<SessionRow> Rows { get; init; } = [];
	public IReadOnlyList<ActivityRow> Activities { get; init; } = [];

	public string Count { get; init; } = "0";
	public string TimePlayed { get; init; } = "0 m";
	public string Earned { get; init; } = "—";

	/// <summary>Everything earned over all the time played.</summary>
	public string AverageRate { get; init; } = "—";

	/// <summary>The best session's rate and date: "212 M/h · 3 Dec".</summary>
	public string BestRate { get; init; } = "—";

	public bool HasSessions => Rows.Count > 0;

	/// <param name="history">Ended sessions, newest first.</param>
	/// <param name="current">The session being played, shown first; ignored once it's in the history.</param>
	public static SessionHistoryDisplay From(IReadOnlyList<SessionStats> history, SessionStats? current, DateTime utcNow)
	{
		var sessions = new List<SessionStats>(history.Count + 1);
		if (current is { End: null } && (history.Count == 0 || history[0].Start != current.Start))
			sessions.Add(current);
		foreach (var session in history)
			sessions.Add(session);

		if (sessions.Count == 0)
			return Empty;

		var rates = new double?[sessions.Count];
		double best = 0;
		var bestIndex = -1;
		for (var i = 0; i < sessions.Count; i++)
		{
			rates[i] = sessions[i].CreditsPerHour(utcNow);
			if (rates[i] is { } rate && rate > best)
			{
				best = rate;
				bestIndex = i;
			}
		}

		var rows = new SessionRow[sessions.Count];
		for (var i = 0; i < rows.Length; i++)
			rows[i] = Row(sessions[i], rates[i], best, utcNow);

		var played = TimeSpan.Zero;
		long exploration = 0, organic = 0, missions = 0, combat = 0, trade = 0;
		foreach (var session in sessions)
		{
			played += session.Duration(utcNow);
			exploration += session.ExplorationEarnings;
			organic += session.OrganicEarnings;
			missions += session.MissionEarnings;
			combat += session.CombatEarnings;
			trade += session.TradeEarnings;
		}

		var total = exploration + organic + missions + combat + trade;
		return new SessionHistoryDisplay
		{
			Rows = rows,
			Activities = ByActivity(total, ("Exploration", exploration), ("Exobiology", organic), ("Missions", missions),
				("Combat", combat), ("Trade & mining", trade)),
			Count = sessions.Count.ToString("#,0", CultureInfo.InvariantCulture),
			TimePlayed = SessionDisplay.Time(played),
			Earned = Credits(total),
			AverageRate = played >= SessionStats.MinimumForRate && total > 0 ? Credits((long)(total / played.TotalHours)) + "/h" : "—",
			BestRate = bestIndex < 0
				? "—"
				: $"{Credits((long)best)}/h · {sessions[bestIndex].Start.ToLocalTime().ToString("d MMM", CultureInfo.CurrentCulture)}"
		};
	}

	private static SessionRow Row(SessionStats session, double? rate, double best, DateTime utcNow)
	{
		var current = session.End is null;
		return new SessionRow(
			session.Start,
			current ? "Now" : session.Start.ToLocalTime().ToString("ddd d MMM HH:mm", CultureInfo.CurrentCulture),
			SessionDisplay.Time(session.Duration(utcNow)),
			$"{session.Jumps.ToString("#,0", CultureInfo.InvariantCulture)} jumps · {session.Distance.ToString("#,0", CultureInfo.InvariantCulture)} ly",
			Credits(session.Earnings),
			rate is { } value && value > 0 ? Credits((long)value) + "/h" : "—",
			rate is { } share && share > 0 && best > 0 ? Math.Round(100 * share / best, 1) : 0,
			Credits(session.ExplorationEarnings),
			Credits(session.OrganicEarnings),
			Credits(session.MissionEarnings),
			Credits(session.CombatEarnings),
			Credits(session.TradeEarnings),
			current);
	}

	/// <summary>The activities that earned something, most first.</summary>
	private static ActivityRow[] ByActivity(long total, params (string Name, long Credits)[] activities) =>
	[
		.. activities
			.Where(a => a.Credits > 0)
			.OrderByDescending(a => a.Credits)
			.Select(a =>
			{
				var share = total > 0 ? Math.Round(100.0 * a.Credits / total, 1) : 0;
				return new ActivityRow(a.Name, Credits(a.Credits), share,
					$"{share.ToString("0.#", CultureInfo.InvariantCulture)}%");
			})
	];

	/// <summary>"312.5 M"; "—" for nothing; a trade loss shows with its sign.</summary>
	internal static string Credits(long credits) => credits switch
	{
		> 0 => ((decimal)credits).ToCompact(),
		< 0 => "−" + ((decimal)-credits).ToCompact(),
		_ => "—"
	};
}
