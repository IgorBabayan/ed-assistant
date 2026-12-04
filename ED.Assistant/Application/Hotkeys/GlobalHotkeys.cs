namespace ED.Assistant.Application.Hotkeys;

internal static class GlobalHotkeys
{
	/// <summary>The current platform's hotkeys; created lazily, so nothing starts until one is set.</summary>
	public static IGlobalHotkeys Create()
	{
		if (OperatingSystem.IsWindows())
			return new WindowsGlobalHotkeys();
		if (OperatingSystem.IsMacOS())
			return new MacGlobalHotkeys();
		if (OperatingSystem.IsLinux())
		{
			if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
				return new UnsupportedGlobalHotkeys("Global hotkeys need an X11 display (DISPLAY isn't set).");
			return new X11GlobalHotkeys(IsWayland()
				? "On Wayland, hotkeys only reach ED Assistant while an X11 (XWayland) window, such as the game, has focus."
				: null);
		}

		return new UnsupportedGlobalHotkeys("Global hotkeys aren't supported on this system.");
	}

	private static bool IsWayland() =>
		string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase) ||
		!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));
}
