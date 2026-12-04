using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Application.Hotkeys;

/// <summary>
/// XGrabKey on the root window, through an X connection of its own on a thread of its own (so
/// the app's own X connection is never touched from here). The thread sleeps in poll() on the
/// connection until a key arrives or a request is waiting; it starts with the first registration.
/// Each grab is repeated with Caps Lock and Num Lock, which X counts as modifiers.
/// </summary>
internal sealed class X11GlobalHotkeys(string? limitation) : IGlobalHotkeys
{
	private const string LibX11 = "libX11.so.6";
	private const int KeyPress = 2;
	private const int GrabModeAsync = 1;
	private const uint LockMask = 2;
	private const uint Mod2Mask = 16;       // Num Lock
	private const uint UsedModifiers = 1 | 4 | 8 | 64;
	private const int PollTimeoutMs = 250;
	private const int XEventSize = 192;
	private const short PollIn = 1;

	private static readonly uint[] LockVariants = [0, LockMask, Mod2Mask, LockMask | Mod2Mask];

	private readonly ConcurrentQueue<Action> _requests = new();
	private readonly List<(int Id, int KeyCode, uint Modifiers)> _grabs = [];
	private readonly Lock _lock = new();
	private TaskCompletionSource<bool>? _started;
	private volatile bool _stopping;
	private IntPtr _display;
	private IntPtr _root;

	// The X error handler is global: kept alive while installed, set only around our own grabs
	private static readonly XErrorHandler OurHandler = OnXError;
	private static readonly Lock GrabLock = new();
	private static IntPtr _grabDisplay;
	private static XErrorHandler? _previousHandler;
	private static volatile bool _grabFailed;

	private delegate int XErrorHandler(IntPtr display, IntPtr errorEvent);

	public string? Limitation { get; } = limitation;

	public event Action<int>? Pressed;

	public async Task<bool> RegisterAsync(int id, HotkeyGesture gesture)
	{
		if (!await EnsureThreadAsync().ConfigureAwait(false))
			return false;
		return await Run(() => Grab(id, gesture)).ConfigureAwait(false);
	}

	// Nothing to undo when the thread never started or found no display
	public Task UnregisterAllAsync() => _started?.Task is not { IsCompletedSuccessfully: true, Result: true } ? Task.CompletedTask : Run(() =>
	{
		foreach (var (_, keyCode, modifiers) in _grabs)
		{
			foreach (var variant in LockVariants)
				XUngrabKey(_display, keyCode, modifiers | variant, _root);
		}
		_grabs.Clear();
		XFlush(_display);
		return true;
	});

	public void Dispose() => _stopping = true;

	private bool Grab(int id, HotkeyGesture gesture)
	{
		var keysym = XStringToKeysym(gesture.X11KeysymName);
		var keyCode = keysym == IntPtr.Zero ? 0 : XKeysymToKeycode(_display, keysym);
		if (keyCode == 0)
			return false;

		var modifiers = gesture.X11Modifiers;
		lock (GrabLock)
		{
			_grabDisplay = _display;
			_grabFailed = false;
			var previous = XSetErrorHandler(Marshal.GetFunctionPointerForDelegate(OurHandler));
			_previousHandler = previous == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<XErrorHandler>(previous);
			try
			{
				foreach (var variant in LockVariants)
					XGrabKey(_display, keyCode, modifiers | variant, _root, 0, GrabModeAsync, GrabModeAsync);
				// Errors (another client holds the key: BadAccess) arrive only once the server answered
				XSync(_display, 0);
			}
			finally
			{
				XSetErrorHandler(previous);
				_previousHandler = null;
				_grabDisplay = IntPtr.Zero;
			}
		}

		if (_grabFailed)
		{
			foreach (var variant in LockVariants)
				XUngrabKey(_display, keyCode, modifiers | variant, _root);
			XFlush(_display);
			return false;
		}

		_grabs.Add((id, keyCode, modifiers));
		return true;
	}

	private static int OnXError(IntPtr display, IntPtr errorEvent)
	{
		if (display == _grabDisplay)
		{
			_grabFailed = true;
			return 0;
		}

		// Someone else's connection (the app's own): theirs to handle
		return _previousHandler?.Invoke(display, errorEvent) ?? 0;
	}

	private async Task<bool> Run(Func<bool> request)
	{
		var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		_requests.Enqueue(() =>
		{
			try
			{
				result.SetResult(request());
			}
			catch (Exception ex)
			{
				result.SetException(ex);
			}
		});
		return await result.Task.ConfigureAwait(false);
	}

	private Task<bool> EnsureThreadAsync()
	{
		lock (_lock)
		{
			if (_started is not null)
				return _started.Task;

			_started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			new Thread(Loop) { IsBackground = true, Name = "Global hotkeys" }.Start();
			return _started.Task;
		}
	}

	private void Loop()
	{
		try
		{
			_display = XOpenDisplay(IntPtr.Zero);
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			Debug.WriteLine($"Global hotkeys: libX11 not available: {ex.Message}");
		}

		if (_display == IntPtr.Zero)
		{
			_started!.SetResult(false);
			return;
		}

		_root = XDefaultRootWindow(_display);
		var fd = XConnectionNumber(_display);
		_started!.SetResult(true);

		var buffer = Marshal.AllocHGlobal(XEventSize);
		try
		{
			while (!_stopping)
			{
				while (_requests.TryDequeue(out var request))
					request();

				while (XPending(_display) > 0)
				{
					XNextEvent(_display, buffer);
					if (Marshal.ReadInt32(buffer) != KeyPress)
						continue;

					// XKeyEvent on 64-bit: state at 80, keycode at 84
					var state = (uint)Marshal.ReadInt32(buffer, 80) & UsedModifiers;
					var keyCode = Marshal.ReadInt32(buffer, 84);
					foreach (var grab in _grabs)
					{
						if (grab.KeyCode == keyCode && grab.Modifiers == state)
							Raise(grab.Id);
					}
				}

				var poll = new PollFd { Fd = fd, Events = PollIn };
				Poll(ref poll, 1, _requests.IsEmpty ? PollTimeoutMs : 0);
			}
		}
		finally
		{
			Marshal.FreeHGlobal(buffer);
			XCloseDisplay(_display);
		}
	}

	private void Raise(int id)
	{
		try
		{
			Pressed?.Invoke(id);
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"Hotkey handler failed: {ex}");
		}
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct PollFd
	{
		public int Fd;
		public short Events;
		public short Revents;
	}

	[DllImport("libc", EntryPoint = "poll", SetLastError = true)]
	private static extern int Poll(ref PollFd fds, ulong count, int timeoutMs);

	[DllImport(LibX11)] private static extern IntPtr XOpenDisplay(IntPtr name);
	[DllImport(LibX11)] private static extern int XCloseDisplay(IntPtr display);
	[DllImport(LibX11)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
	[DllImport(LibX11)] private static extern int XConnectionNumber(IntPtr display);
	[DllImport(LibX11)] private static extern IntPtr XStringToKeysym([MarshalAs(UnmanagedType.LPStr)] string name);
	[DllImport(LibX11)] private static extern byte XKeysymToKeycode(IntPtr display, IntPtr keysym);
	[DllImport(LibX11)] private static extern int XGrabKey(IntPtr display, int keyCode, uint modifiers, IntPtr window, int ownerEvents, int pointerMode, int keyboardMode);
	[DllImport(LibX11)] private static extern int XUngrabKey(IntPtr display, int keyCode, uint modifiers, IntPtr window);
	[DllImport(LibX11)] private static extern int XPending(IntPtr display);
	[DllImport(LibX11)] private static extern int XNextEvent(IntPtr display, IntPtr eventReturn);
	[DllImport(LibX11)] private static extern int XSync(IntPtr display, int discard);
	[DllImport(LibX11)] private static extern int XFlush(IntPtr display);
	[DllImport(LibX11)] private static extern IntPtr XSetErrorHandler(IntPtr handler);
}
