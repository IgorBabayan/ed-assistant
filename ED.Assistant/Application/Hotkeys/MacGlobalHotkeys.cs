using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Application.Hotkeys;

/// <summary>
/// Carbon's RegisterEventHotKey, still the way macOS apps register global hotkeys, and the one that
/// needs no Accessibility permission. Carbon delivers them on the main thread's run loop, which the
/// UI already runs, so every call is made there.
/// </summary>
internal sealed class MacGlobalHotkeys : IGlobalHotkeys
{
	private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
	private const uint KeyboardClass = 0x6B657962;      // 'keyb'
	private const uint HotKeyPressed = 5;
	private const uint DirectObject = 0x2D2D2D2D;       // '----'
	private const uint HotKeyIdType = 0x686B6964;       // 'hkid'
	private const uint Signature = 0x45444153;          // 'EDAS'

	private readonly Dictionary<int, IntPtr> _hotkeys = new();
	private readonly EventHandlerProc _handler;
	private IntPtr _handlerRef;

	private delegate int EventHandlerProc(IntPtr nextHandler, IntPtr theEvent, IntPtr userData);

	public MacGlobalHotkeys() => _handler = OnHotKey;

	public string? Limitation => null;

	public event Action<int>? Pressed;

	public Task<bool> RegisterAsync(int id, HotkeyGesture gesture) => Dispatcher.UIThread.InvokeAsync(() =>
	{
		if (!InstallHandler())
			return false;

		var hotKeyId = new EventHotKeyId { Signature = Signature, Id = (uint)id };
		var status = RegisterEventHotKey(gesture.MacKeyCode, gesture.MacModifiers, hotKeyId, GetApplicationEventTarget(), 0, out var hotKeyRef);
		if (status != 0)
			return false;
		_hotkeys[id] = hotKeyRef;
		return true;
	}).GetTask();

	public Task UnregisterAllAsync() => Dispatcher.UIThread.InvokeAsync(() =>
	{
		foreach (var hotKeyRef in _hotkeys.Values)
			UnregisterEventHotKey(hotKeyRef);
		_hotkeys.Clear();
	}).GetTask();

	public void Dispose()
	{
		// The app is closing: Carbon drops the registrations with the process
	}

	private bool InstallHandler()
	{
		if (_handlerRef != IntPtr.Zero)
			return true;

		try
		{
			var types = new[] { new EventTypeSpec { EventClass = KeyboardClass, EventKind = HotKeyPressed } };
			return InstallEventHandler(GetApplicationEventTarget(), Marshal.GetFunctionPointerForDelegate(_handler),
				(uint)types.Length, types, IntPtr.Zero, out _handlerRef) == 0;
		}
		catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
		{
			Debug.WriteLine($"Global hotkeys: Carbon not available: {ex.Message}");
			return false;
		}
	}

	private int OnHotKey(IntPtr nextHandler, IntPtr theEvent, IntPtr userData)
	{
		if (GetEventParameter(theEvent, DirectObject, HotKeyIdType, IntPtr.Zero,
			    (uint)Marshal.SizeOf<EventHotKeyId>(), IntPtr.Zero, out var hotKeyId) == 0 && hotKeyId.Signature == Signature)
		{
			try
			{
				Pressed?.Invoke((int)hotKeyId.Id);
			}
			catch (Exception ex)
			{
				Debug.WriteLine($"Hotkey handler failed: {ex}");
			}
		}

		return 0;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct EventTypeSpec
	{
		public uint EventClass;
		public uint EventKind;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct EventHotKeyId
	{
		public uint Signature;
		public uint Id;
	}

	[DllImport(Carbon)] private static extern IntPtr GetApplicationEventTarget();

	[DllImport(Carbon)]
	private static extern int InstallEventHandler(IntPtr target, IntPtr handler, uint numTypes,
		[In] EventTypeSpec[] list, IntPtr userData, out IntPtr handlerRef);

	[DllImport(Carbon)]
	private static extern int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyId id, IntPtr target,
		uint options, out IntPtr hotKeyRef);

	[DllImport(Carbon)] private static extern int UnregisterEventHotKey(IntPtr hotKeyRef);

	[DllImport(Carbon)]
	private static extern int GetEventParameter(IntPtr theEvent, uint name, uint desiredType, IntPtr actualType,
		uint bufferSize, IntPtr actualSize, out EventHotKeyId data);
}
