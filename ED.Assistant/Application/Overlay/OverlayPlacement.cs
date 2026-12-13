namespace ED.Assistant.Application.Overlay;

/// <summary>Where the overlay window goes when it has no place of its own.</summary>
public static class OverlayPlacement
{
	/// <summary>
	/// The top left corner of the screen's working area (inside the taskbar or the menu bar): the first time it
	/// opens, and when its saved place is on a monitor that is gone.
	/// </summary>
	public static PixelPoint TopLeft(PixelRect workingArea) => workingArea.Position;

	/// <summary>True when the saved place is on none of the screens (the monitor was unplugged).</summary>
	public static bool IsOffScreen(PixelPoint position, IEnumerable<PixelRect> screens) =>
		!screens.Any(screen => screen.Contains(position));
}
