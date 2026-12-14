using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace ED.Assistant.Application.Overlay;

/// <summary>
/// Keeps an overlay window from taking the focus: a click on it (a button, the system name, dragging it) goes to
/// the overlay, but the game stays the active window and keeps the keyboard. Set once, before the window is shown.
/// <list type="bullet">
/// <item>Windows: the WS_EX_NOACTIVATE extended style, kept through Avalonia's own style updates by a styles callback.
/// Such a window moves only when the mouse is released unless it follows WM_MOVING itself, so it does.</item>
/// <item>Linux (X11, XWayland too): WM_HINTS input = False, so the window manager never gives it the focus.</item>
/// <item>macOS and Wayland-native windows: nothing (no public way for an ordinary window).</item>
/// </list>
/// </summary>
internal static class WindowNoActivate
{
	internal const uint WsExNoActivate = 0x08000000;
	private const int GwlExStyle = -20;
	private const uint WmMoving = 0x0216;
	private const uint SwpNoSize = 0x0001, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;

	internal const long XInputHint = 1L << 0;
	private const string LibX11 = "libX11.so.6";

	/// <summary>The extended style with WS_EX_NOACTIVATE added; every other flag is kept.</summary>
	internal static uint ExStyle(uint exStyle) => exStyle | WsExNoActivate;

	/// <summary>The X11 hints with "takes no keyboard input"; the other hints (icon, group …) are kept.</summary>
	internal static XWmHints WithoutInput(XWmHints hints) =>
		hints with { Flags = (nint)(hints.Flags | XInputHint), Input = 0 };

	/// <summary>Makes the window non-activating where the platform allows it; true when it was changed.</summary>
	public static bool Apply(Window window)
	{
		// Shown without taking the focus from the game (a restored overlay at startup), on every platform
		window.ShowActivated = false;

		if (window.TryGetPlatformHandle() is not { } handle || handle.Handle == IntPtr.Zero)
			return false;

		if (OperatingSystem.IsWindows() && handle.HandleDescriptor == "HWND")
			return ApplyWin32(window, handle.Handle);
		if (OperatingSystem.IsLinux() && handle.HandleDescriptor == "XID")
			return ApplyX11(handle.Handle);
		return false;
	}

	private static bool ApplyWin32(Window window, IntPtr hwnd)
	{
		// Avalonia rewrites the extended style when window properties change: the callback keeps the flag in
		Win32Properties.AddWindowStylesCallback(window, static (style, exStyle) => (style, ExStyle(exStyle)));
		Win32Properties.AddWndProcHookCallback(window, FollowWhileMoving);

		var current = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
		SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(current | WsExNoActivate));
		return true;
	}

	// A non-activating window only shows its outline while dragged: move it with the mouse instead.
	// Called only during a drag, so it costs nothing the rest of the time.
	private static IntPtr FollowWhileMoving(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
	{
		if (msg != WmMoving || lParam == IntPtr.Zero)
			return IntPtr.Zero;

		var rect = Marshal.PtrToStructure<Rect>(lParam);
		SetWindowPos(hwnd, IntPtr.Zero, rect.Left, rect.Top, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
		handled = true;
		return new IntPtr(1);
	}

	private static bool ApplyX11(IntPtr window)
	{
		// A short-lived connection of our own: the hint is a property on the server, read by the WM when the window maps
		var display = XOpenDisplay(IntPtr.Zero);
		if (display == IntPtr.Zero)
			return false;

		try
		{
			var current = XGetWMHints(display, window);
			var hints = current == IntPtr.Zero ? default : Marshal.PtrToStructure<XWmHints>(current);
			if (current != IntPtr.Zero)
				XFree(current);

			var next = WithoutInput(hints);
			XSetWMHints(display, window, ref next);
			XFlush(display);
			return true;
		}
		finally
		{
			XCloseDisplay(display);
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Rect
	{
		public int Left, Top, Right, Bottom;
	}

	/// <summary>Xlib's XWMHints, in its native layout.</summary>
	[StructLayout(LayoutKind.Sequential)]
	internal record struct XWmHints
	{
		public nint Flags;
		public int Input;
		public int InitialState;
		public nint IconPixmap;
		public nint IconWindow;
		public int IconX;
		public int IconY;
		public nint IconMask;
		public nint WindowGroup;
	}

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

	[DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
	private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

	[DllImport(LibX11)] private static extern IntPtr XOpenDisplay(IntPtr name);
	[DllImport(LibX11)] private static extern int XCloseDisplay(IntPtr display);
	[DllImport(LibX11)] private static extern IntPtr XGetWMHints(IntPtr display, IntPtr window);
	[DllImport(LibX11)] private static extern int XSetWMHints(IntPtr display, IntPtr window, ref XWmHints hints);
	[DllImport(LibX11)] private static extern int XFree(IntPtr data);
	[DllImport(LibX11)] private static extern int XFlush(IntPtr display);
}
