using System.Globalization;
using ED.Assistant.Domain.Combat;
using ED.Assistant.Extensions;

namespace ED.Assistant.Presentation.Helpers.Combat;

/// <summary>One faction's unclaimed vouchers of one kind.</summary>
/// <param name="Kind">"Bounty" or "Combat bond".</param>
/// <param name="Where">Where to cash them in.</param>
public sealed record VoucherRow(string Kind, string Faction, string Amount, string Count, string Where, bool IsBond);

/// <summary>The Combat page, ready to bind.</summary>
public sealed record CombatDisplay
{
	public static CombatDisplay Empty { get; } = new();

	public string Bounties { get; init; } = "—";
	public string Bonds { get; init; } = "—";

	/// <summary>"12 kills".</summary>
	public string Kills { get; init; } = "0";

	/// <summary>Combat vouchers cashed in this session.</summary>
	public string Redeemed { get; init; } = "—";

	public IReadOnlyList<VoucherRow> Vouchers { get; init; } = [];

	public bool HasVouchers => Vouchers.Count > 0;

	/// <param name="redeemed">The session's combat earnings (vouchers cashed in).</param>
	public static CombatDisplay From(CombatLedger ledger, long redeemed)
	{
		if (ledger.Vouchers.Count == 0 && ledger.Kills == 0 && redeemed <= 0)
			return Empty;

		return new CombatDisplay
		{
			Bounties = Credits(ledger.Bounties),
			Bonds = Credits(ledger.CombatBonds),
			Kills = ledger.Kills.ToString("#,0", CultureInfo.InvariantCulture),
			Redeemed = Credits(redeemed),
			Vouchers = [.. ledger.Vouchers.Select(Row)]
		};
	}

	internal static VoucherRow Row(Voucher voucher)
	{
		var bond = voucher.Kind == VoucherKind.CombatBond;
		var earned = voucher.Systems.Count == 0 ? string.Empty : string.Join(", ", voucher.Systems.TakeLast(3));
		var where = bond
			? earned.Length > 0 ? $"A {voucher.Faction} station in {earned}" : $"A {voucher.Faction} station where you fought"
			: earned.Length > 0 ? $"A {voucher.Faction} station, or Interstellar Factors · earned in {earned}" : $"A {voucher.Faction} station, or Interstellar Factors";

		return new VoucherRow(
			bond ? "Combat bond" : "Bounty",
			voucher.Faction,
			Credits(voucher.Amount),
			voucher.Count == 1 ? "1 kill" : $"{voucher.Count.ToString("#,0", CultureInfo.InvariantCulture)} kills",
			where,
			bond);
	}

	internal static string Credits(long credits) => credits > 0 ? ((decimal)credits).ToCompact() : "—";
}
