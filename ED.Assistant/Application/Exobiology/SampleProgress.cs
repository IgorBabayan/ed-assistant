namespace ED.Assistant.Application.Exobiology;

/// <summary>The species being sampled and how far the commander is from its earlier samples.</summary>
/// <param name="Species">"Stratum Tectonicas".</param>
/// <param name="SpeciesId">Codex name of the species.</param>
/// <param name="Samples">Samples taken so far: 1 or 2 (the third completes the species).</param>
/// <param name="ColonyRange">Metres the next sample must be from every earlier one; null if unknown.</param>
/// <param name="NearestDistance">Metres to the closest earlier sample; null while the position is unknown.</param>
public sealed record SampleProgress(
	string Species,
	string SpeciesId,
	string BodyName,
	int Samples,
	double? ColonyRange,
	double? NearestDistance)
{
	/// <summary>Far enough from every earlier sample to take the next one.</summary>
	public bool IsClear => NearestDistance is { } distance && ColonyRange is { } range && distance >= range;
}
