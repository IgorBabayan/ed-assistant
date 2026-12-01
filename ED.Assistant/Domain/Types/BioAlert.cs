namespace ED.Assistant.Domain.Types;

public sealed record BioAlert(
    long SystemAddress,
    int BodyId,
    string BodyName,
    int Count,
    string[]? Genera);

/// <summary>A sample of a species was taken: <paramref name="Samples"/> of 3 (3 = complete).</summary>
public sealed record SampleAlert(
    long SystemAddress,
    int BodyId,
    string Species,
    int Samples);
