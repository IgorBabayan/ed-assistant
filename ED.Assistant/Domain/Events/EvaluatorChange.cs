namespace ED.Assistant.Domain.Events;

public abstract record EvaluatorChange(DateTime Timestamp);

public sealed record OrganicSampled(DateTime Timestamp, long SystemAddress, int BodyId,
    string SpeciesId, bool HasFirstFootStep)
    : EvaluatorChange(Timestamp);

public sealed record OrganicDataSold(DateTime Timestamp, IReadOnlyList<string> SpeciesIds)
    : EvaluatorChange(Timestamp);

/// <summary>
/// The second sample of a species: it does not complete it. Versions before 1.0.31 recorded the species
/// at this moment; the row they wrote (same species, body and timestamp) is removed. The species is recorded
/// again by <see cref="OrganicSampled"/> when the third sample (Analyse) completes it.
/// </summary>
public sealed record OrganicSampleIncomplete(DateTime Timestamp, long SystemAddress, int BodyId, string SpeciesId)
    : EvaluatorChange(Timestamp);

/// <summary>
/// The commander died: every organic sample carried and not yet sold is lost. Rows from before
/// <see cref="EvaluatorChange.Timestamp"/> stop counting as carried.
/// </summary>
public sealed record OrganicDataLost(DateTime Timestamp) : EvaluatorChange(Timestamp);
