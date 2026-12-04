using System.Globalization;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Domain.Session;
using ED.Assistant.Extensions;

namespace ED.Assistant.Presentation.Helpers.Dashboard;

/// <summary>Ready-to-bind texts for the dashboard's "This session" strip.</summary>
public sealed record SessionDisplay
{
	/// <summary>Unsold organic data from this value up is shown as at risk.</summary>
	public const decimal AtRiskValue = 50_000_000m;

	public static SessionDisplay Hidden { get; } = new();

	public bool IsVisible { get; init; }

	/// <summary>"2 h 14 m", "2 h 14 m · game closed", "38 m · 1 death".</summary>
	public string Duration { get; init; } = string.Empty;

	/// <summary>"37 jumps · 1,512 ly".</summary>
	public string Travel { get; init; } = string.Empty;

	/// <summary>"42 scanned · 6 mapped · 3 species".</summary>
	public string Discoveries { get; init; } = string.Empty;

	/// <summary>Sold this session plus this session's samples still carried: "312.5 M" or "—".</summary>
	public string Earned { get; init; } = string.Empty;

	/// <summary>"140 M/h"; "—" in the first minutes.</summary>
	public string Rate { get; init; } = string.Empty;

	/// <summary>Carried organic data: "180 M", "—" when none or not read yet.</summary>
	public string Unsold { get; init; } = string.Empty;

	/// <summary>Enough unsold data that dying would hurt.</summary>
	public bool IsAtRisk { get; init; }

	/// <summary>The strip for the session, with the carried value and this session's share of it.</summary>
	public static SessionDisplay From(SessionStats? session, DateTime nowUtc, IUnsoldDataService? unsold) =>
		session is null
			? Hidden
			: From(session, nowUtc, unsold?.UnsoldOrganicValue, unsold?.CollectedSince(session.Start) ?? 0);

	/// <param name="session">The session, or null before a login.</param>
	/// <param name="nowUtc">Now, for the time played.</param>
	/// <param name="unsold">All organic data carried, or null when not read yet.</param>
	/// <param name="collected">The part of <paramref name="unsold"/> sampled this session: earned, but not sold yet.</param>
	public static SessionDisplay From(SessionStats? session, DateTime nowUtc, decimal? unsold, decimal collected = 0)
	{
		if (session is null)
			return Hidden;

		var duration = Time(session.Duration(nowUtc));
		if (session.End is not null)
			duration += " · game closed";
		if (session.Deaths > 0)
			duration += session.Deaths == 1 ? " · 1 death" : $" · {Number(session.Deaths)} deaths";

		return new SessionDisplay
		{
			IsVisible = true,
			Duration = duration,
			Travel = $"{Plural(session.Jumps, "jump")} · {session.Distance.ToString("#,0", CultureInfo.InvariantCulture)} ly",
			Discoveries = $"{Number(session.BodiesScanned)} scanned · {Number(session.BodiesMapped)} mapped · {Number(session.SpeciesAnalysed)} species",
			Earned = Credits(session.Earnings + collected),
			Rate = session.CreditsPerHour(nowUtc, collected) is { } rate && rate > 0 ? Credits((decimal)rate) + "/h" : "—",
			Unsold = Credits(unsold ?? 0),
			IsAtRisk = unsold >= AtRiskValue
		};
	}

	/// <summary>"2 h 14 m", "38 m", "0 m".</summary>
	internal static string Time(TimeSpan time) => time.TotalHours >= 1
		? $"{Number((int)time.TotalHours)} h {Number(time.Minutes)} m"
		: $"{Number(time.Minutes)} m";

	private static string Credits(decimal credits) => credits > 0 ? credits.ToCompact() : "—";

	private static string Number(int value) => value.ToString("#,0", CultureInfo.InvariantCulture);

	private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{Number(count)} {noun}s";
}
