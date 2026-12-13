namespace ED.Assistant.Presentation.Helpers.Overlay;

/// <summary>
/// The overlay's title: the current system. Its planets and biological signals are counted by
/// <see cref="OverlayExplorationDisplay"/>.
/// </summary>
public sealed record OverlaySystemDisplay
{
	public const string WaitingText = "Waiting for the game…";

	/// <summary>Before the journal names a system: the title shows <see cref="WaitingText"/>, which is not copyable.</summary>
	public static OverlaySystemDisplay Waiting { get; } = new();

	/// <summary>The current system; empty while <see cref="IsWaiting"/>.</summary>
	public string SystemName { get; init; } = string.Empty;

	public bool IsWaiting => SystemName.Length == 0;

	public static OverlaySystemDisplay From(JournalState state)
	{
		var system = state.FSDJump?.StarSystem ?? state.Location?.StarSystem;
		return string.IsNullOrWhiteSpace(system) ? Waiting : new OverlaySystemDisplay { SystemName = system };
	}
}
