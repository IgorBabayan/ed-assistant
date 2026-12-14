using Avalonia.Controls.ApplicationLifetimes;

namespace ED.Assistant.Extensions;

public static class Utils
{
	public static Window GetMainWindow()
	{
		if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
		    {
			    MainWindow: not null
		    } desktop)
		{
			return desktop.MainWindow;
		}

		throw new InvalidOperationException("MainWindow not found.");
	}

	/// <summary>
	/// The window a dialog belongs to: the most recently opened visible dialog, or the main window. The always-on-top
	/// overlays have no owner and are skipped, so a dialog never centres on (or hides behind) an overlay.
	/// </summary>
	public static Window GetTopWindow()
	{
		if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
		{
			var top = PickDialogOwner(desktop.Windows, desktop.MainWindow, static w => w.IsVisible, static w => w.Owner);
			if (top is not null)
				return top;
		}

		return GetMainWindow();
	}

	/// <summary>
	/// The last visible window that is the main window or owned by another window (a dialog); null when none is.
	/// Ownerless windows other than the main one (the overlays) are never a dialog's owner.
	/// </summary>
	internal static T? PickDialogOwner<T>(IReadOnlyList<T> windows, T? main, Func<T, bool> isVisible, Func<T, object?> owner)
		where T : class
	{
		for (var i = windows.Count - 1; i >= 0; i--)
		{
			var window = windows[i];
			if (isVisible(window) && (ReferenceEquals(window, main) || owner(window) is not null))
				return window;
		}

		return null;
	}
}
