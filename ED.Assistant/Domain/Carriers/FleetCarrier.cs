using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Carriers;

/// <summary>A jump the carrier has scheduled.</summary>
/// <param name="Departure">When it leaves (UTC).</param>
public sealed record CarrierJump(string System, string? Body, long SystemAddress, DateTime Departure);

/// <summary>
/// The commander's own fleet carrier as the journal last described it: CarrierStats for the whole
/// picture, then jump requests, cancellations, fuel deposits and bank moves. Immutable: each change
/// makes a new record, so journal state snapshots share it. What depends on the time (has the jump
/// left, is the cooldown over) is asked with a time, nothing runs in the background.
/// </summary>
public sealed record FleetCarrier
{
	/// <summary>Tritium tank size, tons.</summary>
	public const int FuelCapacity = 1000;

	/// <summary>Without a departure time in the request, the game's usual wait before the jump.</summary>
	public static readonly TimeSpan DefaultCountdown = TimeSpan.FromMinutes(15);

	/// <summary>Estimated wait after a jump before the next one can be scheduled.</summary>
	public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

	public long Id { get; init; }
	public string Callsign { get; init; } = string.Empty;
	public string Name { get; init; } = string.Empty;

	/// <summary>Where it was last known to be; null before a location.</summary>
	public string? System { get; init; }
	public long? SystemAddress { get; init; }

	/// <summary>Tritium in the tank, tons; null before CarrierStats.</summary>
	public int? Fuel { get; init; }

	public double JumpRange { get; init; }
	public double JumpRangeMax { get; init; }

	public long? Balance { get; init; }
	public long? Reserve { get; init; }
	public long? Available { get; init; }

	public int Capacity { get; init; }
	public int FreeSpace { get; init; }
	public int Cargo { get; init; }

	public string DockingAccess { get; init; } = string.Empty;
	public bool AllowNotorious { get; init; }
	public bool PendingDecommission { get; init; }

	/// <summary>The jump scheduled last; still set once it left (see <see cref="Settle"/>).</summary>
	public CarrierJump? Jump { get; init; }

	/// <summary>When the last jump that left departed; for the cooldown.</summary>
	public DateTime? LastDeparture { get; init; }

	/// <summary>Squadron carriers write the same events: only the commander's own carrier is followed.</summary>
	public static bool IsOwn(string? carrierType) =>
		string.IsNullOrWhiteSpace(carrierType) || string.Equals(carrierType, "FleetCarrier", StringComparison.OrdinalIgnoreCase);

	/// <summary>The full picture from CarrierStats; the location and jump of the same carrier are kept.</summary>
	public static FleetCarrier From(CarrierStatsEvent e, FleetCarrier? known)
	{
		ArgumentNullException.ThrowIfNull(e);

		var same = known?.Id == e.CarrierId ? known : null;
		return new FleetCarrier
		{
			Id = e.CarrierId,
			Callsign = e.Callsign?.Trim() ?? string.Empty,
			Name = e.Name?.Trim() ?? string.Empty,
			System = same?.System,
			SystemAddress = same?.SystemAddress,
			Fuel = Math.Clamp(e.FuelLevel, 0, FuelCapacity),
			JumpRange = e.JumpRangeCurr,
			JumpRangeMax = e.JumpRangeMax,
			Balance = e.Finance?.CarrierBalance,
			Reserve = e.Finance?.ReserveBalance,
			Available = e.Finance?.AvailableBalance,
			Capacity = e.SpaceUsage?.TotalCapacity ?? 0,
			FreeSpace = e.SpaceUsage?.FreeSpace ?? 0,
			Cargo = e.SpaceUsage?.Cargo ?? 0,
			DockingAccess = e.DockingAccess?.Trim() ?? string.Empty,
			AllowNotorious = e.AllowNotorious,
			PendingDecommission = e.PendingDecommission,
			Jump = same?.Jump,
			LastDeparture = same?.LastDeparture
		};
	}

	/// <summary>
	/// A jump that left by <paramref name="now"/> becomes the location. Called with each carrier
	/// event's time, so a new request after an unseen jump starts from the right system.
	/// </summary>
	public FleetCarrier Settle(DateTime now) => Jump is { } jump && jump.Departure <= now
		? this with { System = jump.System, SystemAddress = jump.SystemAddress, Jump = null, LastDeparture = jump.Departure }
		: this;

	public FleetCarrier WithJump(CarrierJumpRequestEvent e) => Settle(e.Timestamp) with
	{
		Jump = new CarrierJump(
			e.SystemName?.Trim() ?? string.Empty,
			string.IsNullOrWhiteSpace(e.Body) ? null : e.Body.Trim(),
			e.SystemAddress,
			e.DepartureTime ?? e.Timestamp + DefaultCountdown)
	};

	public FleetCarrier WithJumpCancelled(DateTime when) => Settle(when) with { Jump = null };

	/// <summary>The game says where the carrier is (at login): that wins over what was worked out.</summary>
	public FleetCarrier WithLocation(CarrierUpdateEvent e)
	{
		var settled = Settle(e.Timestamp);
		return string.IsNullOrWhiteSpace(e.StarSystem)
			? settled
			: settled with { System = e.StarSystem.Trim(), SystemAddress = e.SystemAddress ?? settled.SystemAddress };
	}

	public FleetCarrier WithFuel(int total) => this with { Fuel = Math.Clamp(total, 0, FuelCapacity) };

	public FleetCarrier WithFinance(CarrierFinance finance) => this with
	{
		Balance = finance.CarrierBalance,
		Reserve = finance.ReserveBalance,
		Available = finance.AvailableBalance
	};

	public FleetCarrier WithBalance(long balance) => this with { Balance = balance };

	/// <summary>Where the carrier is at <paramref name="now"/>: the destination once the jump left.</summary>
	public string? SystemAt(DateTime now) => Jump is { } jump && jump.Departure <= now ? jump.System : System;

	/// <summary>The jump still to leave at <paramref name="now"/>, if any.</summary>
	public CarrierJump? PendingJumpAt(DateTime now) => Jump is { } jump && jump.Departure > now ? jump : null;

	/// <summary>When the estimated cooldown after the last jump ends, if it hasn't by <paramref name="now"/>.</summary>
	public DateTime? CooldownEndsAt(DateTime now)
	{
		var departed = Jump is { } jump && jump.Departure <= now ? jump.Departure : LastDeparture;
		return departed is { } time && time + Cooldown > now ? time + Cooldown : null;
	}
}
