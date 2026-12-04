using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Combat;

public enum VoucherKind
{
	/// <summary>Cashed in at a station of the faction that issued it, or at Interstellar Factors.</summary>
	Bounty,

	/// <summary>Cashed in at a station of the faction fought for, in the conflict's system.</summary>
	CombatBond
}

/// <summary>Unclaimed vouchers of one kind from one faction.</summary>
/// <param name="Systems">Where they were earned, latest last.</param>
public sealed record Voucher(VoucherKind Kind, string Faction, long Amount, int Count, IReadOnlyList<string> Systems);

/// <summary>
/// Bounty vouchers and combat bonds earned and not cashed in yet, by faction, and the kills since
/// the last login. Cashing in a faction's vouchers clears them; a death loses them all.
/// Immutable: each change makes a new ledger, so journal state snapshots share it.
/// </summary>
public sealed class CombatLedger
{
	public static CombatLedger Empty { get; } = new([], 0);

	private CombatLedger(Voucher[] vouchers, int kills)
	{
		Vouchers = vouchers;
		Kills = kills;
	}

	/// <summary>Biggest first.</summary>
	public IReadOnlyList<Voucher> Vouchers { get; }

	/// <summary>Bounties and combat bonds earned since the last login.</summary>
	public int Kills { get; }

	public long Bounties => Vouchers.Where(v => v.Kind == VoucherKind.Bounty).Sum(v => v.Amount);
	public long CombatBonds => Vouchers.Where(v => v.Kind == VoucherKind.CombatBond).Sum(v => v.Amount);
	public long Total => Vouchers.Sum(v => v.Amount);

	public CombatLedger WithBounty(BountyEvent e, string? system)
	{
		ArgumentNullException.ThrowIfNull(e);

		var vouchers = Vouchers.ToList();
		if (e.Rewards is { Count: > 0 } rewards)
		{
			foreach (var reward in rewards)
				Add(vouchers, VoucherKind.Bounty, Name(reward.Faction, reward.FactionLocalised), reward.Reward, system);
		}
		else if (e.Reward is { } amount)
		{
			Add(vouchers, VoucherKind.Bounty, Name(e.Faction, e.FactionLocalised), amount, system);
		}

		return new CombatLedger(Sort(vouchers), Kills + 1);
	}

	public CombatLedger WithBond(FactionKillBondEvent e, string? system)
	{
		ArgumentNullException.ThrowIfNull(e);

		var vouchers = Vouchers.ToList();
		Add(vouchers, VoucherKind.CombatBond, Name(e.AwardingFaction, e.AwardingFactionLocalised), e.Reward, system);
		return new CombatLedger(Sort(vouchers), Kills + 1);
	}

	/// <summary>
	/// The game cashes in a faction's vouchers all at once: those factions' vouchers go. A voucher
	/// that names no faction cashed in every voucher of its kind.
	/// </summary>
	public CombatLedger WithRedeemed(RedeemVoucherEvent e)
	{
		ArgumentNullException.ThrowIfNull(e);

		VoucherKind kind;
		if (e.IsBounty)
			kind = VoucherKind.Bounty;
		else if (e.IsCombatBond)
			kind = VoucherKind.CombatBond;
		else
			return this;

		var factions = (e.Factions ?? [])
			.Select(f => f.Faction)
			.Append(e.Faction)
			.Where(f => !string.IsNullOrWhiteSpace(f))
			.Select(f => Name(f, null))
			.ToHashSet(StringComparer.OrdinalIgnoreCase);

		var kept = Vouchers
			.Where(v => v.Kind != kind || (factions.Count > 0 && !factions.Contains(v.Faction)))
			.ToArray();
		return kept.Length == Vouchers.Count ? this : new CombatLedger(kept, Kills);
	}

	/// <summary>Dying loses every unclaimed voucher.</summary>
	public CombatLedger WithDeath() => Vouchers.Count == 0 ? this : new CombatLedger([], Kills);

	/// <summary>A new login: the kills count again, the vouchers are still unclaimed.</summary>
	public CombatLedger ResetKills() => Kills == 0 ? this : new CombatLedger([.. Vouchers], 0);

	private static void Add(List<Voucher> vouchers, VoucherKind kind, string faction, long amount, string? system)
	{
		if (amount <= 0)
			return;

		var index = vouchers.FindIndex(v => v.Kind == kind && string.Equals(v.Faction, faction, StringComparison.OrdinalIgnoreCase));
		var place = string.IsNullOrWhiteSpace(system) ? null : system.Trim();
		if (index < 0)
		{
			vouchers.Add(new Voucher(kind, faction, amount, 1, place is null ? [] : [place]));
			return;
		}

		var known = vouchers[index];
		var systems = place is null || known.Systems.Contains(place, StringComparer.OrdinalIgnoreCase)
			? known.Systems
			: [.. known.Systems, place];
		vouchers[index] = known with { Amount = known.Amount + amount, Count = known.Count + 1, Systems = systems };
	}

	private static Voucher[] Sort(List<Voucher> vouchers) => [.. vouchers.OrderByDescending(v => v.Amount)];

	/// <summary>"$faction_Federation;" with "Federation" localised → "Federation".</summary>
	private static string Name(string? faction, string? localised)
	{
		if (!string.IsNullOrWhiteSpace(localised))
			return localised.Trim();
		if (string.IsNullOrWhiteSpace(faction))
			return "Unknown faction";

		var name = faction.Trim();
		if (name.StartsWith("$faction_", StringComparison.OrdinalIgnoreCase))
			name = name["$faction_".Length..].TrimEnd(';');
		return name;
	}
}
