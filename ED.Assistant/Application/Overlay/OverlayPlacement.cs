namespace ED.Assistant.Application.Overlay;

/// <summary>Where an overlay window goes when it has no place of its own.</summary>
public static class OverlayPlacement
{
	/// <summary>
	/// The top left corner of the screen's working area (inside the taskbar or the menu bar): where the exobiology
	/// &amp; explorer popup opens the first time.
	/// </summary>
	public static PixelPoint TopLeft(PixelRect workingArea) => workingArea.Position;

	/// <summary>The middle of the working area for a window of <paramref name="size"/> (DIPs): where the overlay opens.</summary>
	public static PixelPoint Center(PixelRect workingArea, Size size, double scaling) => new(
		workingArea.X + (workingArea.Width - (int)(size.Width * scaling)) / 2,
		workingArea.Y + (workingArea.Height - (int)(size.Height * scaling)) / 2);

	/// <summary>True when the saved place is on none of the screens (the monitor was unplugged).</summary>
	public static bool IsOffScreen(PixelPoint position, IEnumerable<PixelRect> screens) =>
		!screens.Any(screen => screen.Contains(position));
}
