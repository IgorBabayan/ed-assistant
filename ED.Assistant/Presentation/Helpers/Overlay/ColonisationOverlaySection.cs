using ED.Assistant.Domain.Colonisation;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Colonisation;

namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>
/// "CONSTRUCTION": the site being worked on (its system, click to copy), its progress and the
/// commodities it needs most. Hidden without an active site.
/// </summary>
public sealed class ColonisationOverlaySection(IJournalStateStore stateStore) : JournalOverlaySection(stateStore)
{
	/// <summary>Commodities listed; the overlay is narrow.</summary>
	internal const int MaxCommodities = 3;

	// The trips depend on the ship: rebuilt when either changes
	protected override object SourceOf(JournalState state) => (state.Colonisation, state.Ship);

	// Both parts are immutable: the same references mean the same block
	protected override bool SameSource(object? previous, object? current) =>
		previous is (ColonisationLog log, var ship) && current is (ColonisationLog nextLog, var nextShip) &&
		ReferenceEquals(log, nextLog) && ReferenceEquals(ship, nextShip);

	protected override PluginOverlayContent? Build(JournalState state, DateTime utcNow) =>
		Content(state.Colonisation, state.Ship?.CargoCapacity ?? 0);

	internal static PluginOverlayContent? Content(ColonisationLog log, int cargoCapacity)
	{
		if (log.Current is not { } project)
			return null;

		var detail = ProjectDetail.From(project, cargoCapacity);
		var lines = new List<string>(MaxCommodities + 1)
		{
			detail.Trips == "—" ? $"{detail.Progress} · {detail.Remaining} left" : $"{detail.Progress} · {detail.Remaining} left · {detail.Trips}"
		};
		lines.AddRange(project.Resources
			.Where(r => !r.IsDone)
			.Take(MaxCommodities)
			.Select(r => $"{r.Name} {ColonisationDisplay.Tons(r.Remaining)}"));

		var hasSystem = detail.System != "—";
		return new PluginOverlayContent("CONSTRUCTION", hasSystem ? detail.System : detail.Name, lines, CopyHeadline: hasSystem);
	}
}
