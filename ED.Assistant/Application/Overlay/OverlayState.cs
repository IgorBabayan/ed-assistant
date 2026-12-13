namespace ED.Assistant.Application.Overlay;

/// <summary>The overlay window between runs: open or not, where, how see-through, and pinned on top or not.</summary>
/// <param name="X">Left edge in screen pixels; null until the commander moves it.</param>
/// <param name="Y">Top edge in screen pixels; null until the commander moves it.</param>
/// <param name="Opacity">0.4 … 1.</param>
/// <param name="IsPinned">Kept above the other windows (the game); unpinned it goes behind them like any window.</param>
public sealed record OverlayState(bool IsOpen = false, int? X = null, int? Y = null, double Opacity = OverlayState.DefaultOpacity,
	bool IsPinned = true)
{
	public const double DefaultOpacity = 0.9;
	public const double MinOpacity = 0.4;

	/// <summary>The steps the opacity button goes through.</summary>
	public static IReadOnlyList<double> OpacitySteps { get; } = [1.0, 0.9, 0.75, 0.6];

	public bool HasPosition => X is not null && Y is not null;

	/// <summary>The next step after the current opacity, back to fully opaque after the last.</summary>
	public double NextOpacity()
	{
		for (var i = 0; i < OpacitySteps.Count; i++)
		{
			if (Opacity > OpacitySteps[i] - 0.001)
				return OpacitySteps[(i + 1) % OpacitySteps.Count];
		}
		return OpacitySteps[0];
	}
}
