using System.Collections.Immutable;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Domain.Engineering;

/// <summary>How far the commander is with an engineer, as EngineerProgress says.</summary>
public enum EngineerAccess
{
	Known,
	Invited,
	Acquainted,
	Unlocked,
	Barred
}

/// <param name="Name">As the journal wrote it.</param>
/// <param name="Grade">The grade unlocked with the engineer (1–5); null until unlocked.</param>
/// <param name="GradeProgress">Percent of the way to the next grade.</param>
public sealed record EngineerStanding(string Name, EngineerAccess Access, int? Grade, int? GradeProgress)
{
	public bool IsUnlocked => Access == EngineerAccess.Unlocked;

	/// <summary>
	/// The grade this engineer takes a blueprint to now: the lower of the engineer's best for it and
	/// the grade unlocked with them. 0 while locked.
	/// </summary>
	public int GradeFor(int blueprintMaxGrade) => IsUnlocked ? Math.Min(blueprintMaxGrade, Grade ?? 1) : 0;
}

/// <summary>
/// Every engineer the commander has heard of, by name. The login's list replaces it; later lines
/// update one engineer. Immutable, shared by journal state snapshots.
/// </summary>
public sealed class EngineerRoster
{
	public static EngineerRoster Empty { get; } = new(ImmutableDictionary.Create<string, EngineerStanding>(StringComparer.Ordinal));

	private readonly ImmutableDictionary<string, EngineerStanding> _byKey;

	private EngineerRoster(ImmutableDictionary<string, EngineerStanding> byKey) => _byKey = byKey;

	/// <summary>An EngineerProgress line has been read.</summary>
	public bool IsKnown => !_byKey.IsEmpty;

	public int Count => _byKey.Count;

	public int UnlockedCount => _byKey.Values.Count(s => s.IsUnlocked);

	public EngineerStanding? Find(string? name) =>
		name is not null && _byKey.TryGetValue(EngineerCatalog.Key(name), out var standing) ? standing : null;

	/// <summary>The login's list: replaces what was known.</summary>
	public EngineerRoster WithAll(IEnumerable<EngineerProgressItem> engineers)
	{
		var builder = ImmutableDictionary.CreateBuilder<string, EngineerStanding>(StringComparer.Ordinal);
		foreach (var item in engineers)
		{
			if (Standing(item, null) is { } standing)
				builder[EngineerCatalog.Key(standing.Name)] = standing;
		}
		return new EngineerRoster(builder.ToImmutable());
	}

	/// <summary>One engineer changed: what the line leaves out stays as it was.</summary>
	public EngineerRoster With(EngineerProgressItem item)
	{
		if (string.IsNullOrWhiteSpace(item.Engineer))
			return this;
		var key = EngineerCatalog.Key(item.Engineer);
		_byKey.TryGetValue(key, out var before);
		return Standing(item, before) is { } standing && standing != before
			? new EngineerRoster(_byKey.SetItem(key, standing))
			: this;
	}

	private static EngineerStanding? Standing(EngineerProgressItem item, EngineerStanding? before)
	{
		if (string.IsNullOrWhiteSpace(item.Engineer))
			return null;

		// A grade without a word on access: only an unlocked engineer has one
		var access = Enum.TryParse<EngineerAccess>(item.Progress, ignoreCase: true, out var parsed)
			? parsed
			: item.Rank is not null ? EngineerAccess.Unlocked : before?.Access ?? EngineerAccess.Known;
		var grade = item.Rank is { } rank ? Math.Clamp(rank, 0, 5) : before?.Grade;
		var progress = item.RankProgress is { } percent ? Math.Clamp(percent, 0, 100) : before?.GradeProgress;
		return new EngineerStanding(item.Engineer.Trim(), access, grade, progress);
	}
}
