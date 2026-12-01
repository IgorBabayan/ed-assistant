using System.Globalization;
using ED.Assistant.Domain.Types;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.ViewModels.Evaluator;
using EvaluatorEntity = ED.Assistant.Data.Evaluator.Evaluator;

namespace ED.Assistant.Presentation.Helpers.Evaluator;

/// <summary>Builds the Evaluator rows, its summary and its filters. No UI, no database.</summary>
public static class EvaluatorRows
{
	public const int FirstFootfallMultiplier = 5;
	public const int SamplesPerSpecies = 3;

	public const string FilterAll = "All";
	public const string FilterCollected = "Collected";
	public const string FilterInProgress = "In progress";

	public const string SortTotal = "Total value (↓)";
	public const string SortBase = "Base value (↓)";
	public const string SortName = "Name";
	public const string SortNewest = "Newest";

	public static IReadOnlyList<string> Sorts { get; } = [SortTotal, SortBase, SortName, SortNewest];

	/// <summary>An unsold species from the database: all three samples were taken.</summary>
	public static EvaluatorRowViewModel FromEntity(EvaluatorEntity entity) => new()
	{
		Key = $"db:{entity.Id}",
		Name = entity.Genus.Name,
		GenusId = entity.Genus.Id,
		SystemAddress = entity.SystemAddress,
		BodyId = entity.BodyId,
		Samples = SamplesPerSpecies,
		BaseValue = entity.Genus.Value,
		Multiplier = entity.HasFirstFootStep ? FirstFootfallMultiplier : 1,
		Total = entity.Total,
		Distance = FormatDistance(entity.Genus.Distance),
		// SQLite returns Kind=Unspecified; journal timestamps are UTC
		Date = DateTime.SpecifyKind(entity.DateCreation, DateTimeKind.Utc)
	};

	/// <summary>
	/// Species of the current system with one or two of their three samples: not collected yet,
	/// shown so the commander sees what is still missing. They are not counted in the totals.
	/// </summary>
	public static IReadOnlyList<EvaluatorRowViewModel> InProgress(JournalState state, IReadOnlyList<Genus> catalog)
	{
		if (state.CurrentSystemAddress is not { } address)
			return [];

		var byCodex = catalog
			.GroupBy(g => g.CodexName, StringComparer.OrdinalIgnoreCase)
			.ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

		var rows = new List<EvaluatorRowViewModel>();
		foreach (var group in state.Organics
			         .Where(o => o.SystemAddress == address)
			         .GroupBy(o => (o.BodyId, Species: o.SpeciesId.ToLowerInvariant())))
		{
			var events = group.OrderBy(e => e.Timestamp).ToArray();
			var samples = SampleCount(events);
			if (samples is <= 0 or >= SamplesPerSpecies)
				continue;

			var latest = events[^1];
			byCodex.TryGetValue(latest.SpeciesId, out var genus);

			// Same rule as JournalStateApplier.HasFirstFootStep
			var firstFootfall = state.Scans.TryGetValue(latest.BodyId, out var scan)
			                    && scan.SystemAddress == address
			                    && !scan.WasFootfalled;
			var baseValue = genus?.Value ?? 0;
			var multiplier = firstFootfall ? FirstFootfallMultiplier : 1;

			rows.Add(new EvaluatorRowViewModel
			{
				Key = $"progress:{latest.BodyId}:{group.Key.Species}",
				Name = genus?.Name ?? (string.IsNullOrWhiteSpace(latest.Species) ? latest.SpeciesId : latest.Species),
				GenusId = genus?.Id,
				SystemAddress = address,
				BodyId = latest.BodyId,
				Samples = samples,
				BaseValue = baseValue,
				Multiplier = multiplier,
				Total = baseValue * multiplier,
				Distance = genus is null ? "—" : FormatDistance(genus.Distance),
				Date = latest.Timestamp.ToUniversalTime()
			});
		}

		return rows;
	}

	/// <summary>1 after Log, 2 after the first Sample, 3 after Analyse (the game writes Log, Sample, Sample + Analyse).</summary>
	public static int SampleCount(IEnumerable<ScanOrganicEvent> events)
	{
		var count = 0;
		string? previous = null;

		foreach (var e in events)
		{
			if (e.ScanType == ScanType.Log)
				count = 1;
			else if (e.ScanType == ScanType.Sample && previous != ScanType.Sample.ToString())
				count = Math.Min(2, count + 1);
			else if (e.ScanType == ScanType.Analyse)
				count = SamplesPerSpecies;

			previous = e.ScanType;
		}

		return count;
	}

	public static IReadOnlyList<EvaluatorRowViewModel> Apply(IEnumerable<EvaluatorRowViewModel> rows,
		string? filter, string? search, string? sort)
	{
		var query = rows;

		if (filter == FilterCollected)
			query = query.Where(r => r.IsCollected);
		else if (filter == FilterInProgress)
			query = query.Where(r => !r.IsCollected);

		if (!string.IsNullOrWhiteSpace(search))
		{
			var text = search.Trim();
			query = query.Where(r => r.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
		}

		var byName = StringComparer.CurrentCultureIgnoreCase;
		return sort switch
		{
			SortBase => [.. query.OrderByDescending(r => r.BaseValue).ThenBy(r => r.Name, byName)],
			SortName => [.. query.OrderBy(r => r.Name, byName)],
			SortNewest => [.. query.OrderByDescending(r => r.Date).ThenBy(r => r.Name, byName)],
			_ => [.. query.OrderByDescending(r => r.Total).ThenBy(r => r.Name, byName)]
		};
	}

	internal static string FormatDistance(double distance) =>
		distance > 0 ? distance.ToString("#,0.##", CultureInfo.InvariantCulture) + " m" : "—";

	internal static string Money(decimal value) => value > 0 ? value.ToMillions() : "—";
}
