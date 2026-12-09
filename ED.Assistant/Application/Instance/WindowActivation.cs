namespace ED.Assistant.Application.Instance;

/// <summary>How the main window comes back when another start asks for it.</summary>
internal static class WindowActivation
{
	/// <summary>
	/// A minimized window returns to the state it had before (maximized stays maximized); any other state is kept.
	/// </summary>
	public static WindowState RestoredState(WindowState current, WindowState lastShown)
		=> current != WindowState.Minimized
			? current
			: lastShown == WindowState.Minimized ? WindowState.Normal : lastShown;
}
