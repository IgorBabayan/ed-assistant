using System.Globalization;
using ED.Assistant.Domain.Powerplay;
using ED.Assistant.Extensions;

namespace ED.Assistant.Presentation.Helpers.Powerplay;

/// <summary>One power's progress towards taking an unoccupied or contested system.</summary>
public sealed record ConflictRow(string Power, double Percent, string PercentText, bool IsOwn);

/// <summary>The Powerplay page and overlay block, ready to bind.</summary>
public sealed record PowerplayDisplay
{
	public static PowerplayDisplay Empty { get; } = new();

	public bool IsPledged { get; init; }

	/// <summary>The power, or "Not pledged".</summary>
	public string Power { get; init; } = "Not pledged";

	/// <summary>"Rank 42".</summary>
	public string Rank { get; init; } = "—";

	/// <summary>0…100 of the way to the next rank.</summary>
	public double RankProgress { get; init; }

	/// <summary>"6,240 merits to rank 43".</summary>
	public string NextRank { get; init; } = string.Empty;

	/// <summary>"123,456".</summary>
	public string Merits { get; init; } = "—";

	/// <summary>"+1,240 this session".</summary>
	public string SessionMerits { get; init; } = string.Empty;

	/// <summary>"12 d 4 h".</summary>
	public string Pledged { get; init; } = "—";

	/// <summary>Salary paid this session: "2.5 M"; "—" when none.</summary>
	public string Salary { get; init; } = "—";

	public bool HasSystem { get; init; }
	public string SystemName { get; init; } = string.Empty;

	/// <summary>"Nakato Kaine", or "No power" for a system nobody holds.</summary>
	public string Controller { get; init; } = string.Empty;

	/// <summary>"Fortified", "Unoccupied"...</summary>
	public string State { get; init; } = string.Empty;

	public bool HasControl { get; init; }

	/// <summary>0…100.</summary>
	public double ControlPercent { get; init; }

	/// <summary>"42%".</summary>
	public string Control { get; init; } = string.Empty;

	/// <summary>"Reinforced 12,345 · undermined 6,789".</summary>
	public string Activity { get; init; } = string.Empty;

	/// <summary>"Also present: Edmund Mahon, Zemina Torval".</summary>
	public string OtherPowers { get; init; } = string.Empty;

	/// <summary>The system is held by the commander's power.</summary>
	public bool IsOwnSystem { get; init; }

	public IReadOnlyList<ConflictRow> Conflict { get; init; } = [];

	public bool HasConflict => Conflict.Count > 0;
	public bool HasOtherPowers => OtherPowers.Length > 0;

	public static PowerplayDisplay From(PowerplayStatus status, DateTime utcNow)
	{
		if (!status.IsPledged && status.System is not { HasPowerplay: true })
			return Empty;

		var system = status.System is { HasPowerplay: true } known ? known : null;
		var own = status.Power;
		return new PowerplayDisplay
		{
			IsPledged = status.IsPledged,
			Power = own ?? "Not pledged",
			Rank = status.IsPledged ? $"Rank {Number(status.Rank)}" : "—",
			RankProgress = status.IsPledged ? Math.Round(status.RankProgress, 1) : 0,
			NextRank = status.MeritsToNextRank is { } next ? $"{Number(next)} merits to rank {Number(status.Rank + 1)}" : string.Empty,
			Merits = status.IsPledged ? Number(status.Merits) : "—",
			SessionMerits = status.SessionMerits > 0 ? $"+{Number(status.SessionMerits)} this session" : string.Empty,
			Pledged = status.PledgedAtTime(utcNow) is { } pledged ? Duration(pledged) : "—",
			Salary = status.SessionSalary > 0 ? ((decimal)status.SessionSalary).ToCompact() : "—",
			HasSystem = system is not null,
			SystemName = system?.SystemName ?? string.Empty,
			Controller = system?.ControllingPower ?? "No power",
			State = system?.State ?? string.Empty,
			HasControl = system?.ControlProgress is not null,
			ControlPercent = system?.ControlProgress is { } progress ? Math.Round(Math.Min(progress, 1) * 100, 1) : 0,
			Control = system?.ControlProgress is { } value ? Percent(value) : string.Empty,
			Activity = system is null || system.Reinforcement + system.Undermining == 0
				? string.Empty
				: $"Reinforced {Number(system.Reinforcement)} · undermined {Number(system.Undermining)}",
			OtherPowers = system is null ? string.Empty : Others(system),
			IsOwnSystem = own is not null && string.Equals(system?.ControllingPower, own, StringComparison.OrdinalIgnoreCase),
			Conflict = system is null
				? []
				: [.. system.Conflict.Select(c => new ConflictRow(c.Power, Math.Round(c.Progress * 100, 1), Percent(c.Progress),
					string.Equals(c.Power, own, StringComparison.OrdinalIgnoreCase)))]
		};
	}

	private static string Others(SystemPower system)
	{
		var others = system.Powers
			.Where(p => !string.Equals(p, system.ControllingPower, StringComparison.OrdinalIgnoreCase))
			.ToArray();
		return others.Length == 0 ? string.Empty : "Also present: " + string.Join(", ", others);
	}

	/// <summary>"12 d 4 h", "5 h 12 m".</summary>
	internal static string Duration(TimeSpan time) => time.TotalDays >= 1
		? $"{Number((int)time.TotalDays)} d {Number(time.Hours)} h"
		: $"{Number((int)time.TotalHours)} h {Number(time.Minutes)} m";

	internal static string Percent(double fraction) => $"{(fraction * 100).ToString("0.#", CultureInfo.InvariantCulture)}%";

	internal static string Number(long value) => value.ToString("#,0", CultureInfo.InvariantCulture);
}
