using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace ED.Assistant.Application.Instance;

/// <summary>
/// Keeps ED Assistant to one running copy per user. The first copy holds an exclusive lock on a file (the OS
/// drops it even when the process crashes) and listens on a named pipe. A later start asks it over the pipe to
/// bring its window to the front, then quits. The listener only awaits the pipe: it costs no CPU while idle.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
	internal const byte ActivateRequest = 0xA1;
	internal const byte Acknowledged = 0x5A;
	internal const string LockFileName = "instance.lock";

	private const string AppId = "ed-assistant";
	private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(2);

	private readonly FileStream _lock;
	private readonly string _pipeName;
	private readonly CancellationTokenSource _stop = new();
	private Task? _listener;
	private bool _disposed;

	private SingleInstance(FileStream fileLock, string pipeName)
	{
		_lock = fileLock;
		_pipeName = pipeName;
	}

	/// <summary>Per-user folder of the lock file (local, never roaming).</summary>
	public static string DefaultLockDirectory => IOPath.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
		AppId);

	public static string DefaultPipeName => PipeNameFor(Environment.UserName);

	/// <summary>
	/// One pipe per user: on Linux and macOS pipes are sockets in the shared temp folder. Short on purpose,
	/// macOS caps a socket path at 104 bytes and its temp folder is already long.
	/// </summary>
	internal static string PipeNameFor(string userName)
	{
		Span<byte> hash = stackalloc byte[32];
		SHA256.HashData(Encoding.UTF8.GetBytes(userName.ToUpperInvariant()), hash);
		return $"{AppId}-{Convert.ToHexStringLower(hash[..8])}";
	}

	/// <summary>
	/// Becomes the running copy, or hands over to the one already running. Returns null when another copy runs:
	/// it was asked to show its window (or holds the lock without answering), and this start should quit.
	/// </summary>
	/// <remarks>
	/// Retries cover the two moments the running copy can't answer: it is starting (lock taken, pipe not open yet)
	/// or shutting down (pipe closed, lock not released yet, e.g. right after an update restarts the app).
	/// </remarks>
	public static SingleInstance? Claim(string lockDirectory, string pipeName,
		int attempts = 30, TimeSpan? retryDelay = null, TimeSpan? connectTimeout = null)
	{
		var delay = retryDelay ?? TimeSpan.FromMilliseconds(250);
		var timeout = connectTimeout ?? TimeSpan.FromMilliseconds(500);

		for (var attempt = 0; attempt < attempts; attempt++)
		{
			if (TryAcquire(lockDirectory, pipeName) is { } owned)
				return owned;

			if (SignalPrimaryAsync(pipeName, timeout).GetAwaiter().GetResult())
				return null;

			Thread.Sleep(delay);
		}

		// Something holds the lock and doesn't answer: a second copy would share its database, so don't start one
		Trace.WriteLine("Another ED Assistant holds the instance lock but doesn't answer; not starting a second one.");
		return null;
	}

	/// <summary>Takes the lock, or returns null while another copy holds it.</summary>
	public static SingleInstance? TryAcquire(string lockDirectory, string pipeName)
	{
		Directory.CreateDirectory(lockDirectory);
		try
		{
			// FileShare.None is a sharing lock on Windows and flock(LOCK_EX) on Linux/macOS; the file is never
			// deleted, since deleting it would let two copies lock two different files of the same name
			var stream = new FileStream(IOPath.Combine(lockDirectory, LockFileName), FileMode.OpenOrCreate,
				FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.None);
			return new SingleInstance(stream, pipeName);
		}
		catch (IOException)
		{
			return null;
		}
	}

	/// <summary>Answers later starts; <paramref name="onActivate"/> runs on a pool thread for each one.</summary>
	public void Listen(Action onActivate)
	{
		ObjectDisposedException.ThrowIf(_disposed, this);
		if (_listener is not null || _stop.IsCancellationRequested)
			throw new InvalidOperationException("Already listening.");

		RemoveStaleSocket();
		_listener = Task.Run(() => ListenAsync(onActivate, _stop.Token));
	}

	/// <summary>Asks the running copy to bring its window to the front; false when nothing answered in time.</summary>
	public static async Task<bool> SignalPrimaryAsync(string pipeName, TimeSpan timeout)
	{
		try
		{
			using var cts = new CancellationTokenSource(timeout);
			await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
				PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
			await client.ConnectAsync(cts.Token).ConfigureAwait(false);

			var buffer = new byte[sizeof(int)];
			await client.ReadExactlyAsync(buffer, cts.Token).ConfigureAwait(false);

			// Windows only lets the process the user just started give away the foreground
			if (OperatingSystem.IsWindows())
				AllowForeground(BinaryPrimitives.ReadInt32LittleEndian(buffer));

			buffer[0] = ActivateRequest;
			await client.WriteAsync(buffer.AsMemory(0, 1), cts.Token).ConfigureAwait(false);
			await client.FlushAsync(cts.Token).ConfigureAwait(false);

			await client.ReadExactlyAsync(buffer.AsMemory(0, 1), cts.Token).ConfigureAwait(false);
			return buffer[0] == Acknowledged;
		}
		catch (Exception ex) when (ex is OperationCanceledException or TimeoutException or IOException
			                           or UnauthorizedAccessException or EndOfStreamException)
		{
			return false;
		}
	}

	private async Task ListenAsync(Action onActivate, CancellationToken stop)
	{
		var buffer = new byte[sizeof(int)];
		while (!stop.IsCancellationRequested)
		{
			try
			{
				await using var server = new NamedPipeServerStream(_pipeName, PipeDirection.InOut, 1,
					PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
				await server.WaitForConnectionAsync(stop).ConfigureAwait(false);

				using var request = CancellationTokenSource.CreateLinkedTokenSource(stop);
				request.CancelAfter(RequestTimeout);

				BinaryPrimitives.WriteInt32LittleEndian(buffer, Environment.ProcessId);
				await server.WriteAsync(buffer, request.Token).ConfigureAwait(false);
				await server.FlushAsync(request.Token).ConfigureAwait(false);

				await server.ReadExactlyAsync(buffer.AsMemory(0, 1), request.Token).ConfigureAwait(false);
				if (buffer[0] != ActivateRequest)
					continue;

				try
				{
					onActivate();
				}
				catch (Exception ex)
				{
					// A failed activation must not stop answering the next start
					Trace.WriteLine($"Bringing the window to the front failed: {ex}");
				}

				buffer[0] = Acknowledged;
				await server.WriteAsync(buffer.AsMemory(0, 1), request.Token).ConfigureAwait(false);
				await server.FlushAsync(request.Token).ConfigureAwait(false);
			}
			catch (OperationCanceledException) when (stop.IsCancellationRequested)
			{
				return;
			}
			catch (Exception ex) when (ex is OperationCanceledException or IOException or EndOfStreamException)
			{
				// The other start gave up or went away mid-request: wait for the next one
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Instance pipe failed: {ex}");
				try
				{
					// Don't spin if the pipe can't be opened at all
					await Task.Delay(TimeSpan.FromSeconds(1), stop).ConfigureAwait(false);
				}
				catch (OperationCanceledException)
				{
					return;
				}
			}
		}
	}

	/// <summary>
	/// On Linux/macOS a pipe is a socket file in the temp folder, and a crashed copy leaves it behind, which would
	/// stop the server from binding. Holding the lock means no live copy uses it.
	/// </summary>
	private void RemoveStaleSocket()
	{
		if (OperatingSystem.IsWindows())
			return;

		try
		{
			File.Delete(IOPath.Combine(IOPath.GetTempPath(), "CoreFxPipe_" + _pipeName));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
		}
	}

	[SupportedOSPlatform("windows")]
	private static void AllowForeground(int processId)
	{
		if (processId > 0)
			AllowSetForegroundWindow(processId);
	}

	[SupportedOSPlatform("windows")]
	[DllImport("user32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool AllowSetForegroundWindow(int processId);

	/// <summary>
	/// Stops answering later starts but keeps the lock. Call it as soon as the app begins shutting down: a start
	/// that comes in meanwhile (an update relaunching the app) must not be told to quit by a copy that is leaving.
	/// It finds no answer instead and waits in <see cref="Claim"/> until the lock is free.
	/// </summary>
	public void StopListening()
	{
		if (_stop.IsCancellationRequested)
			return;

		_stop.Cancel();
		try
		{
			_listener?.Wait(TimeSpan.FromSeconds(1));
		}
		catch (AggregateException)
		{
		}
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;

		StopListening();
		_stop.Dispose();
		// Last: a new start may take over as soon as the lock goes
		_lock.Dispose();
	}
}
