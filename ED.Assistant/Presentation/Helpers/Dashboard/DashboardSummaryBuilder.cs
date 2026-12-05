using System.Globalization;
using ED.Assistant.Domain.DTO;
using ED.Assistant.Domain.Ships;
using ED.Assistant.Presentation.ViewModels.Dashboard;

namespace ED.Assistant.Presentation.Helpers.Dashboard;

internal static class DashboardSummaryBuilder
{
	private const string Separator = "  ·  ";

	public static DashboardSummary Build(JournalState state)
	{
		var jump = state.FSDJump;
		var location = state.Location;
		var loadGame = state.LoadGame;

		// FSDJump carries the system details; a newer Location in another system (game reload,
		// carrier jump) makes them stale, so only its name is shown then.
		var jumpIsCurrent = jump is not null &&
		                    (location is null || location.Timestamp <= jump.Timestamp ||
		                     location.SystemAddress == jump.SystemAddress);
		var system = jumpIsCurrent ? jump : null;
		var systemName = jumpIsCurrent ? jump!.StarSystem : location?.StarSystem;

		var (fuelText, fuelSegments) = Fuel(jump, loadGame);

		return new DashboardSummary
		{
			CommanderName = Text(state.Commander?.Name, DashboardSummary.DefaultCommander),
			Ship = ShipType(state.Ship, loadGame),
			ShipName = ShipTitle(state.Ship, loadGame),
			Credits = loadGame is null
				? DashboardSummary.Missing
				: string.Create(CultureInfo.InvariantCulture, $"{loadGame.Credits:N0} Cr"),
			SystemName = Text(systemName),
			SystemDetails = system is null
				? string.Empty
				: string.Join(Separator, new[] { system.Security, system.Government }.Where(s => !string.IsNullOrWhiteSpace(s))),
			Economy = Text(system?.Economy),
			Allegiance = Text(system?.Allegiance),
			Population = system is null
				? DashboardSummary.Missing
				: system.Population.ToString("N0", CultureInfo.InvariantCulture),
			JumpDistance = system is null
				? DashboardSummary.Missing
				: string.Create(CultureInfo.InvariantCulture, $"{system.JumpDist:0.00} ly"),
			FuelUsed = system is null
				? DashboardSummary.Missing
				: string.Create(CultureInfo.InvariantCulture, $"{system.FuelUsed:0.00} t"),
			FuelLevel = fuelText,
			FuelSegments = fuelSegments
		};
	}

	/// <summary>
	/// The last Loadout unless a newer LoadGame replaced it (a reload, or one on foot): a ship swap
	/// writes a Loadout but no LoadGame.
	/// </summary>
	private static bool LoadoutIsCurrent(ShipLoadout? ship, LoadGameEvent? loadGame) =>
		ship is not null && (loadGame is null || ship.Source.Timestamp >= loadGame.Timestamp);

	/// <summary>"Caspian Explorer", as the game names it, not its journal symbol "Explorer_NX".</summary>
	private static string ShipType(ShipLoadout? ship, LoadGameEvent? loadGame)
	{
		if (LoadoutIsCurrent(ship, loadGame))
			return ship!.TypeName;
		return string.IsNullOrWhiteSpace(loadGame?.Ship) && string.IsNullOrWhiteSpace(loadGame?.ShipLocalised)
			? DashboardSummary.Missing
			: ShipNames.Display(loadGame!.Ship, loadGame.ShipLocalised);
	}

	/// <summary>"Enterprise - SR-2": name and ID plate, like the game shows them; either alone when the other is blank.</summary>
	private static string ShipTitle(ShipLoadout? ship, LoadGameEvent? loadGame)
	{
		var current = LoadoutIsCurrent(ship, loadGame);
		var name = current ? ship!.Name : loadGame?.ShipName?.Trim();
		var ident = current ? ship!.Ident : loadGame?.ShipIdent?.Trim();
		return string.IsNullOrEmpty(name) ? Text(ident)
			: string.IsNullOrEmpty(ident) ? name
			: $"{name} - {ident}";
	}

	/// <summary>The rank closest to its maximum ("Elite" beats "Expert"); the earlier one wins a tie.</summary>
	public static string TopRank(IEnumerable<RankDTO>? ranks)
	{
		RankDTO? best = null;
		var bestRatio = -1.0;

		foreach (var rank in ranks ?? [])
		{
			if (rank.Maximum == 0)
				continue;

			var ratio = (double)rank.Value / rank.Maximum;
			if (ratio > bestRatio)
			{
				best = rank;
				bestRatio = ratio;
			}
		}

		return Text(best?.Level);
	}

	private static (string Text, int Segments) Fuel(FSDJumpEvent? jump, LoadGameEvent? loadGame)
	{
		var capacity = loadGame?.FuelCapacity ?? 0;
		if (capacity <= 0)
			return (DashboardSummary.Missing, 0);

		// Whichever event is newer knows the current tank level
		var level = jump is not null && jump.Timestamp >= loadGame!.Timestamp
			? jump.FuelLevel
			: loadGame!.FuelLevel;

		var percent = (int)Math.Round(Math.Clamp(level / capacity, 0, 1) * 100, MidpointRounding.AwayFromZero);

		// Any fuel lights at least one segment, a full tank lights them all
		var segments = (int)Math.Ceiling(percent * DashboardSummary.FuelSegmentCount / 100.0);

		return (string.Create(CultureInfo.InvariantCulture, $"{percent}%"), segments);
	}

	private static string Text(string? value, string fallback = DashboardSummary.Missing)
		=> string.IsNullOrWhiteSpace(value) ? fallback : value;
}
