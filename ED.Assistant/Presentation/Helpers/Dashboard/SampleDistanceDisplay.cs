using System.Globalization;
using ED.Assistant.Application.Exobiology;

namespace ED.Assistant.Presentation.Helpers.Dashboard;

/// <summary>Ready-to-bind texts for the dashboard's sample distance banner.</summary>
public sealed record SampleDistanceDisplay
{
	public static SampleDistanceDisplay Hidden { get; } = new();

	public bool IsVisible { get; init; }
	public bool IsClear { get; init; }
	public bool IsTooClose => IsVisible && !IsClear;
	public string Species { get; init; } = string.Empty;

	/// <summary>"Sample 1 of 3 · Body 2 a".</summary>
	public string Stage { get; init; } = string.Empty;

	/// <summary>"183 m / 500 m".</summary>
	public string Distance { get; init; } = string.Empty;

	/// <summary>"Clear to sample", "Move 317 m further", "Position unknown".</summary>
	public string Hint { get; init; } = string.Empty;

	/// <summary>0–100: how much of the colony range is behind the commander.</summary>
	public double Percent { get; init; }

	public static SampleDistanceDisplay From(SampleProgress? progress)
	{
		if (progress is null)
			return Hidden;

		var range = progress.ColonyRange;
		var nearest = progress.NearestDistance;

		var stage = $"Sample {progress.Samples.ToString(CultureInfo.InvariantCulture)} of 3";
		if (!string.IsNullOrWhiteSpace(progress.BodyName))
			stage += " · " + progress.BodyName;

		return new SampleDistanceDisplay
		{
			IsVisible = true,
			IsClear = progress.IsClear,
			Species = progress.Species,
			Stage = stage,
			Distance = $"{Metres(nearest)} / {Metres(range)}",
			Hint = (nearest, range) switch
			{
				(null, _) => "Position unknown",
				(_, null) => "Colony range unknown",
				_ when progress.IsClear => "Clear to sample",
				({ } d, { } r) => $"Move {Metres(r - Math.Floor(d))} further"
			},
			Percent = nearest is { } n && range is > 0 ? Math.Clamp(n / range.Value * 100d, 0d, 100d) : 0d
		};
	}

	/// <summary>"183 m", "1,250 m"; "—" when unknown.</summary>
	internal static string Metres(double? metres) => metres is { } m
		? Math.Floor(m).ToString("#,0", CultureInfo.InvariantCulture) + " m"
		: "—";
}
