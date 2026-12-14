using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace ED.Assistant.Application.Overlay;

/// <summary>
/// Lets the mouse pass through a window to whatever is under it (the game). Windows only: the window gets the
/// WS_EX_LAYERED | WS_EX_TRANSPARENT extended styles, the way overlays such as Electron's
/// setIgnoreMouseEvents do it; turned off again it takes the mouse as before. Elsewhere it does nothing (the
/// game runs on Windows; Linux has no general way to do it).
/// </summary>
internal static class WindowClickThrough
{
	private const int GwlExStyle = -20;
	internal const long WsExTransparent = 0x00000020;
	internal const long WsExLayered = 0x00080000;
	private const uint LwaAlpha = 0x2;

	/// <summary>The extended style with or without click-through; <paramref name="keepLayered"/>: the window was layered already.</summary>
	internal static long Style(long current, bool clickThrough, bool keepLayered) => clickThrough
		? current | WsExTransparent | WsExLayered
		: current & ~WsExTransparent & (keepLayered ? ~0L : ~WsExLayered);

	/// <summary>Turns click-through on or off; true when the window was changed.</summary>
	/// <param name="wasLayered">The window was layered before the first change (remembered by the caller).</param>
	public static bool Apply(Window window, bool clickThrough, bool wasLayered)
	{
		if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle() is not { } handle || handle.Handle == IntPtr.Zero)
			return false;

		var hwnd = handle.Handle;
		var current = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
		var next = Style(current, clickThrough, wasLayered);
		if (next == current)
			return false;

		SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(next));
		// A layered window shows nothing until its attributes are set: fully opaque (the content keeps its own opacity)
		if (clickThrough && (current & WsExLayered) == 0)
			SetLayeredWindowAttributes(hwnd, 0, 255, LwaAlpha);
		return true;
	}

	/// <summary>The window is layered already (before any click-through): it stays so when click-through ends.</summary>
	public static bool IsLayered(Window window) =>
		OperatingSystem.IsWindows() && window.TryGetPlatformHandle() is { } handle && handle.Handle != IntPtr.Zero &&
		(GetWindowLongPtr(handle.Handle, GwlExStyle).ToInt64() & WsExLayered) != 0;

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
	private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);
}
