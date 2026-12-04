using System.Globalization;
using ED.Assistant.Domain.Missions;
using ED.Assistant.Extensions;

namespace ED.Assistant.Presentation.Helpers.Missions;

/// <summary>How urgent a mission is: the page colours its time left by it.</summary>
public enum MissionUrgency
{
	None,
	Soon,
	Urgent,
	Expired
}

/// <summary>One row of the missions page, ready to bind.</summary>
/// <param name="DestinationSystem">Click-to-copy system name; "—" when the mission has none.</param>
/// <param name="DestinationStation">Station or settlement; empty when none.</param>
/// <param name="TimeLeft">"2 d 4 h", "42 m", "Expired", "No expiry".</param>
/// <param name="Expires">Local expiry time, "Fri 18:30"; empty when it doesn't expire.</param>
/// <param name="Reward">"1.2 M"; "—" when unknown.</param>
/// <param name="Status">"Hand in", "Wing", or empty.</param>
public sealed record MissionRow(
	long Id,
	string Name,
	string Faction,
	string DestinationSystem,
	string DestinationStation,
	string TimeLeft,
	string Expires,
	string Reward,
	string Status,
	MissionUrgency Urgency)
{
	public bool HasStatus => Status.Length > 0;
	public bool HasFaction => Faction.Length > 0;
	public bool HasStation => DestinationStation.Length > 0;

	/// <summary>An hour or less left, or expired: the time left is shown in red.</summary>
	public bool IsUrgent => Urgency is MissionUrgency.Urgent or MissionUrgency.Expired;

	/// <summary>Six hours or less left: amber.</summary>
	public bool IsSoon => Urgency == MissionUrgency.Soon;
}

/// <summary>Turns the mission log into rows and short texts.</summary>
public static class MissionDisplay
{
	public static readonly TimeSpan UrgentBefore = TimeSpan.FromHours(1);
	public static readonly TimeSpan SoonBefore = TimeSpan.FromHours(6);

	public static IReadOnlyList<MissionRow> Rows(MissionLog log, DateTime utcNow)
	{
		var rows = new MissionRow[log.Missions.Count];
		for (var i = 0; i < rows.Length; i++)
			rows[i] = Row(log.Missions[i], utcNow);
		return rows;
	}

	public static MissionRow Row(Mission mission, DateTime utcNow)
	{
		var left = mission.TimeLeft(utcNow);
		var status = mission.IsRedirected ? "Hand in" : mission.IsWing ? "Wing" : string.Empty;

		return new MissionRow(
			mission.Id,
			mission.Name,
			mission.Faction,
			string.IsNullOrWhiteSpace(mission.DestinationSystem) ? "—" : mission.DestinationSystem,
			mission.DestinationStation,
			TimeLeft(left),
			mission.Expiry is { } expiry
				? expiry.ToLocalTime().ToString("ddd HH:mm", CultureInfo.CurrentCulture)
				: string.Empty,
			Credits(mission.Reward),
			status,
			UrgencyOf(left));
	}

	/// <summary>"2 d 4 h", "3 h 12 m", "42 m", "&lt; 1 m", "Expired"; "No expiry" for null.</summary>
	public static string TimeLeft(TimeSpan? left)
	{
		if (left is not { } time)
			return "No expiry";
		if (time <= TimeSpan.Zero)
			return "Expired";
		if (time.TotalDays >= 1)
			return $"{Number((int)time.TotalDays)} d {Number(time.Hours)} h";
		if (time.TotalHours >= 1)
			return $"{Number((int)time.TotalHours)} h {Number(time.Minutes)} m";
		return time.TotalMinutes >= 1 ? $"{Number((int)time.TotalMinutes)} m" : "< 1 m";
	}

	public static MissionUrgency UrgencyOf(TimeSpan? left) => left switch
	{
		null => MissionUrgency.None,
		{ } time when time <= TimeSpan.Zero => MissionUrgency.Expired,
		{ } time when time <= UrgentBefore => MissionUrgency.Urgent,
		{ } time when time <= SoonBefore => MissionUrgency.Soon,
		_ => MissionUrgency.None
	};

	/// <summary>"1.2 M", "—".</summary>
	public static string Credits(long credits) => credits > 0 ? ((decimal)credits).ToCompact() : "—";

	private static string Number(int value) => value.ToString("#,0", CultureInfo.InvariantCulture);
}
