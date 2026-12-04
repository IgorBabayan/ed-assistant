namespace ED.Assistant.Presentation.ViewModels.System;

public sealed class OrganicPlanetViewModel
{
	public int BodyId { get; init; }

	/// <summary>Name with the summary: "Body 2 (1/3 signals) (1 M - 5 M)".</summary>
	public string BodyName { get; init; } = string.Empty;

	/// <summary>The body's own name, without the summary.</summary>
	public string Name { get; init; } = string.Empty;

	/// <summary>Picture of the body: a <see cref="Helpers.Bodies.BodyKinds"/> value.</summary>
	public string PlanetKind { get; init; } = Helpers.Bodies.BodyKinds.Unknown;

	/// <summary>Biological signals on the body (FSS or DSS).</summary>
	public int SignalCount { get; init; }

	/// <summary>Species with all three samples taken.</summary>
	public int CompletedCount { get; init; }

	/// <summary>"19.01 M" once complete, otherwise the estimated range "1 M - 5 M".</summary>
	public string ValueText { get; init; } = "—";

	/// <summary>
	/// <see cref="ValueText"/> without the partial predictions (Settings → hide partial predictions);
	/// null when they don't change it.
	/// </summary>
	public string? ValueTextWithoutPartial { get; init; }

	/// <summary>The value shown, with or without the partial predictions.</summary>
	public string ValueTextFor(bool hidePartialPredictions) =>
		hidePartialPredictions ? ValueTextWithoutPartial ?? ValueText : ValueText;

	public bool IsComplete { get; init; }

	public ObservableCollection<OrganicSignalViewModel> Signals { get; } = [];
}
