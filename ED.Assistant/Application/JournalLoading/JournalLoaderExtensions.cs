using System.Diagnostics;

namespace ED.Assistant.Application.JournalLoading;

public static class JournalLoaderExtensions
{
	/// <summary>
	/// Reads the journals like <see cref="IJournalLoaderService.LoadLastLogsAsync"/>, but a folder that can't be
	/// read (missing, no journals in it, unreadable file) comes back as a message instead of an exception.
	/// Commands call this: an exception leaving a command closes the app.
	/// </summary>
	/// <returns>Null when the journals were read, else why they weren't.</returns>
	/// <exception cref="OperationCanceledException">Cancelled: callers stop as before.</exception>
	public static async Task<string?> TryLoadLastLogsAsync(this IJournalLoaderService loader,
		CancellationToken cancellationToken = default)
	{
		try
		{
			await loader.LoadLastLogsAsync(cancellationToken);
			return null;
		}
		catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
		{
			throw;
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Reading the journals failed: {ex}");
			return ex.Message;
		}
	}
}
