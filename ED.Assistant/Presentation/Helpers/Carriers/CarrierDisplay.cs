using System.Globalization;
using ED.Assistant.Domain.Carriers;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.Helpers.Missions;

namespace ED.Assistant.Presentation.Helpers.Carriers;

/// <summary>The Carrier page and the overlay block, ready to bind, as of a given time.</summary>
public sealed record CarrierDisplay
{
	public static CarrierDisplay Empty { get; } = new();

	public bool HasCarrier { get; init; }

	/// <summary>The carrier's name, or its callsign when it has none.</summary>
	public string Title { get; init; } = "No fleet carrier";

	/// <summary>"X9X-9XX · docking: all".</summary>
	public string Subtitle { get; init; } = "Open your carrier's management screen in the game: its stats are read from the journal.";

	/// <summary>Where it is; "—" when not known yet.</summary>
	public string Location { get; init; } = "—";

	/// <summary>"541 / 1,000 t".</summary>
	public string Fuel { get; init; } = "—";

	/// <summary>0…100.</summary>
	public double FuelPercent { get; init; }

	public bool IsFuelLow { get; init; }

	/// <summary>"2.2 B".</summary>
	public string Balance { get; init; } = "—";

	/// <summary>"Reserve 120 M · available 2.1 B".</summary>
	public string BalanceDetails { get; init; } = string.Empty;

	/// <summary>"13,525 t free of 25,000 t".</summary>
	public string Space { get; init; } = "—";

	/// <summary>0…100 of the capacity in use.</summary>
	public double SpaceUsedPercent { get; init; }

	/// <summary>"Jumping to Colonia", "Cooling down", "Ready to jump", "No jump seen".</summary>
	public string JumpStatus { get; init; } = "No jump seen";

	/// <summary>"Departs 14:32 · in 12 m", "Next jump about 14:50", "Range 500 ly".</summary>
	public string JumpDetails { get; init; } = string.Empty;

	/// <summary>The destination of the pending jump: click to copy.</summary>
	public string JumpTarget { get; init; } = string.Empty;

	public bool HasPendingJump { get; init; }
	public bool IsCoolingDown { get; init; }

	/// <summary>"Decommission pending", "Notorious commanders allowed"; empty when nothing to flag.</summary>
	public string Notes { get; init; } = string.Empty;

	public bool HasNotes => Notes.Length > 0;

	/// <summary>Below this much tritium a jump of full range may not be possible.</summary>
	public const int LowFuel = 135;

	public static CarrierDisplay From(FleetCarrier? carrier, DateTime utcNow)
	{
		if (carrier is null)
			return Empty;

		var title = carrier.Name.Length > 0 ? carrier.Name : carrier.Callsign.Length > 0 ? carrier.Callsign : "Fleet carrier";
		var subtitle = string.Join(" · ", new[]
		{
			carrier.Name.Length > 0 ? carrier.Callsign : string.Empty,
			carrier.DockingAccess.Length > 0 ? $"docking: {carrier.DockingAccess}" : string.Empty
		}.Where(s => s.Length > 0));

		var pending = carrier.PendingJumpAt(utcNow);
		var cooldown = pending is null ? carrier.CooldownEndsAt(utcNow) : null;
		var (status, details) = pending is { } jump
			? ($"Jumping to {jump.System}", $"Departs {Local(jump.Departure)} · in {MissionDisplay.TimeLeft(jump.Departure - utcNow)}")
			: cooldown is { } end
				? ("Cooling down", $"Next jump about {Local(end)} (estimate)")
				: (carrier.LastDeparture is null && carrier.Jump is null ? "No jump seen" : "Ready to jump",
					carrier.JumpRange > 0 ? $"Range {carrier.JumpRange.ToString("#,0", CultureInfo.InvariantCulture)} ly" : string.Empty);

		var notes = new List<string>(2);
		if (carrier.PendingDecommission)
			notes.Add("Decommission pending");
		if (carrier.AllowNotorious)
			notes.Add("Notorious commanders allowed");

		var used = carrier.Capacity > 0 ? Math.Clamp(100.0 * (carrier.Capacity - carrier.FreeSpace) / carrier.Capacity, 0, 100) : 0;
		return new CarrierDisplay
		{
			HasCarrier = true,
			Title = title,
			Subtitle = subtitle,
			Location = carrier.SystemAt(utcNow) ?? "—",
			Fuel = carrier.Fuel is { } fuel
				? $"{fuel.ToString("#,0", CultureInfo.InvariantCulture)} / {FleetCarrier.FuelCapacity.ToString("#,0", CultureInfo.InvariantCulture)} t"
				: "—",
			FuelPercent = carrier.Fuel is { } level ? 100.0 * level / FleetCarrier.FuelCapacity : 0,
			IsFuelLow = carrier.Fuel is < LowFuel,
			Balance = Credits(carrier.Balance),
			BalanceDetails = carrier.Reserve is null && carrier.Available is null
				? string.Empty
				: $"Reserve {Credits(carrier.Reserve)} · available {Credits(carrier.Available)}",
			Space = carrier.Capacity > 0
				? $"{carrier.FreeSpace.ToString("#,0", CultureInfo.InvariantCulture)} t free of {carrier.Capacity.ToString("#,0", CultureInfo.InvariantCulture)} t"
				: "—",
			SpaceUsedPercent = Math.Round(used, 1),
			JumpStatus = status,
			JumpDetails = details,
			JumpTarget = pending?.System ?? string.Empty,
			HasPendingJump = pending is not null,
			IsCoolingDown = cooldown is not null,
			Notes = string.Join(" · ", notes)
		};
	}

	private static string Credits(long? credits) => credits is > 0 ? ((decimal)credits.Value).ToCompact() : "—";

	private static string Local(DateTime utc) => utc.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture);
}
