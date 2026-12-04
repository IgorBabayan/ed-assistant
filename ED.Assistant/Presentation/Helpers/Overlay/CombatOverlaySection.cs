using ED.Assistant.Domain.Combat;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Combat;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>
/// "VOUCHERS": what a death would lose, the unclaimed bounties and bonds, and the factions owed the
/// most. Hidden while nothing is unclaimed.
/// </summary>
public sealed class CombatOverlaySection(IJournalStateStore stateStore) : JournalOverlaySection(stateStore)
{
	/// <summary>Factions listed; the overlay is narrow.</summary>
	internal const int MaxFactions = 3;

	protected override object SourceOf(JournalState state) => state.Combat;

	protected override PluginOverlayContent? Build(JournalState state, DateTime utcNow) => Content(state.Combat);

	internal static PluginOverlayContent? Content(CombatLedger ledger)
	{
		if (ledger.Total <= 0)
			return null;

		var lines = ledger.Vouchers
			.Take(MaxFactions)
			.Select(v => $"{v.Faction} · {CombatDisplay.Credits(v.Amount)}{(v.Kind == VoucherKind.CombatBond ? " bonds" : string.Empty)}")
			.ToList();
		if (ledger.Vouchers.Count > MaxFactions)
			lines.Add($"+{ledger.Vouchers.Count - MaxFactions} more");

		return new PluginOverlayContent("VOUCHERS", $"{CombatDisplay.Credits(ledger.Total)} unclaimed", lines);
	}
}
