using ED.Assistant.Domain.Mining;

namespace ED.Assistant.Domain.Types;

public sealed record BioAlert(
    long SystemAddress,
    int BodyId,
    string BodyName,
    int Count,
    string[]? Genera);

/// <summary>Something worth saying out loud, from a live journal line (see VoiceAnnouncer).</summary>
public abstract record Announcement(long SystemAddress);

/// <summary>A sample of a species was taken: <paramref name="Samples"/> of 3 (3 = complete).</summary>
/// <param name="SpeciesId">Codex name, e.g. "$Codex_Ent_Stratum_07_Name;": finds the colony range and the value.</param>
/// <param name="FirstFootfall">Nobody had walked on the body before: the species is worth five times more.</param>
public sealed record SampleAlert(
    long SystemAddress,
    int BodyId,
    string Species,
    int Samples,
    string SpeciesId = "",
    string BodyName = "",
    bool FirstFootfall = false) : Announcement(SystemAddress);

/// <summary>Arrived in a system nobody had discovered: its arrival star was never scanned before.</summary>
public sealed record UndiscoveredSystemAlert(
    long SystemAddress,
    string SystemName,
    string StarType) : Announcement(SystemAddress);

/// <summary>
/// The commander's ship hull dropped to <paramref name="Health"/> (0…1): said with the value of the
/// unsold data that a death would lose.
/// </summary>
public sealed record HullDamageAlert(long SystemAddress, double Health) : Announcement(SystemAddress);

/// <summary>Stepped onto a body nobody had walked on before.</summary>
public sealed record FirstFootfallAlert(
    long SystemAddress,
    int BodyId,
    string BodyName) : Announcement(SystemAddress);

/// <summary>A prospector limpet found a motherlode or a valuable material in a good proportion.</summary>
public sealed record ProspectAlert(long SystemAddress, Prospect Prospect) : Announcement(SystemAddress);

/// <summary>Another commander pulled the commander out of supercruise.</summary>
public sealed record PlayerInterdictionAlert(long SystemAddress, string Interdictor, bool Submitted) : Announcement(SystemAddress);

/// <summary>Orbital cruise around a body whose gravity makes landing risky.</summary>
/// <param name="Gravity">Surface gravity in g.</param>
public sealed record HighGravityAlert(long SystemAddress, int BodyId, string BodyName, double Gravity) : Announcement(SystemAddress);

/// <summary>A scanned planet worth mapping: a kind explorers look for, or worth a lot.</summary>
/// <param name="Kind">"Earth-like world", "Terraformable water world".</param>
/// <param name="MappedValue">Estimated credits once mapped with the surface scanner.</param>
/// <param name="FirstDiscovery">Nobody had discovered it before.</param>
/// <param name="AlreadyMapped">Somebody mapped it before.</param>
public sealed record BodyValueAlert(
    long SystemAddress,
    int BodyId,
    string BodyName,
    string Kind,
    long MappedValue,
    bool FirstDiscovery,
    bool AlreadyMapped) : Announcement(SystemAddress);
