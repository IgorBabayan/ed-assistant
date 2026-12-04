using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Application.Hotkeys;

/// <summary>
/// RegisterHotKey on a thread of its own: hotkeys belong to the thread that registered them and
/// arrive in its message queue as WM_HOTKEY. Requests are passed in and the thread woken with a
/// thread message. The thread is started with the first registration.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsGlobalHotkeys : IGlobalHotkeys
{
	private const uint WmHotkey = 0x0312;
	private const uint WmQuit = 0x0012;
	private const uint WmApp = 0x8000;

	private readonly ConcurrentQueue<Action> _requests = new();
	private readonly HashSet<int> _registered = [];
	private readonly Lock _lock = new();
	private Thread? _thread;
	private uint _threadId;
	private TaskCompletionSource? _started;

	public string? Limitation => null;

	public event Action<int>? Pressed;

	public Task<bool> RegisterAsync(int id, HotkeyGesture gesture) =>
		Run(() => RegisterHotKey(IntPtr.Zero, id, gesture.WindowsModifiers, (uint)gesture.WindowsVirtualKey) && _registered.Add(id));

	public Task UnregisterAllAsync() => _thread is null ? Task.CompletedTask : Run(() =>
	{
		foreach (var id in _registered)
			UnregisterHotKey(IntPtr.Zero, id);
		_registered.Clear();
		return true;
	});

	public void Dispose()
	{
		lock (_lock)
		{
			if (_thread is null)
				return;
			PostThreadMessageW(_threadId, WmQuit, UIntPtr.Zero, IntPtr.Zero);
			_thread = null;
		}
	}

	/// <summary>Runs <paramref name="request"/> on the hotkey thread.</summary>
	private async Task<bool> Run(Func<bool> request)
	{
		await EnsureThreadAsync().ConfigureAwait(false);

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
		PostThreadMessageW(_threadId, WmApp, UIntPtr.Zero, IntPtr.Zero);
		return await result.Task.ConfigureAwait(false);
	}

	private Task EnsureThreadAsync()
	{
		lock (_lock)
		{
			if (_started is not null)
				return _started.Task;

			_started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			_thread = new Thread(Loop) { IsBackground = true, Name = "Global hotkeys" };
			_thread.Start();
			return _started.Task;
		}
	}

	private void Loop()
	{
		_threadId = GetCurrentThreadId();
		// Creates the thread's message queue before anyone posts to it
		PeekMessageW(out _, IntPtr.Zero, 0, 0, 0);
		_started!.SetResult();

		while (GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
		{
			if (message.Message == WmHotkey)
			{
				try
				{
					Pressed?.Invoke((int)message.WParam);
				}
				catch (Exception ex)
				{
					Debug.WriteLine($"Hotkey handler failed: {ex}");
				}
			}

			while (_requests.TryDequeue(out var request))
				request();
		}

		foreach (var id in _registered)
			UnregisterHotKey(IntPtr.Zero, id);
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct Msg
	{
		public IntPtr Hwnd;
		public uint Message;
		public UIntPtr WParam;
		public IntPtr LParam;
		public uint Time;
		public int X;
		public int Y;
		public uint Private;
	}

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint virtualKey);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

	[DllImport("user32.dll")]
	private static extern int GetMessageW(out Msg message, IntPtr hWnd, uint filterMin, uint filterMax);

	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool PeekMessageW(out Msg message, IntPtr hWnd, uint filterMin, uint filterMax, uint remove);

	[DllImport("user32.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool PostThreadMessageW(uint threadId, uint message, UIntPtr wParam, IntPtr lParam);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();
}
