using System.Diagnostics;
using System.IO;
using ED.Assistant.Application.Settings;

namespace ED.Assistant.Presentation.ViewModels.Settings;

/// <summary>
/// Settings → General → Backup. The window picks the file (save and open dialogs belong to it)
/// and hands the stream here.
/// </summary>
public sealed partial class BackupSettingsViewModel(ISettingsBackup? backup = null) : ObservableObject
{
	/// <summary>What the last backup or restore did.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasResult))]
	public partial string? Result { get; private set; }

	[ObservableProperty]
	public partial bool IsError { get; private set; }

	/// <summary>A restore waits for the next start.</summary>
	[ObservableProperty]
	public partial bool NeedsRestart { get; private set; }

	public bool HasResult => !string.IsNullOrEmpty(Result);

	public bool IsAvailable => backup is not null;

	public static string SuggestedFileName(DateTime now) => $"ED-Assistant-settings-{now:yyyy-MM-dd}.zip";

	public async Task BackupAsync(Stream zip, CancellationToken cancellationToken = default)
	{
		if (backup is null)
			return;
		try
		{
			var count = await backup.WriteAsync(zip, cancellationToken);
			Show(count == 1 ? "Backed up 1 settings file." : $"Backed up {count} settings files.", error: false);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Settings backup failed: {ex}");
			Show($"The backup couldn't be written: {ex.Message}", error: true);
		}
	}

	public async Task RestoreAsync(Stream zip, CancellationToken cancellationToken = default)
	{
		if (backup is null)
			return;
		try
		{
			var count = await backup.StageRestoreAsync(zip, cancellationToken);
			Show($"{(count == 1 ? "1 settings file" : $"{count} settings files")} restored. Restart ED Assistant to use them.",
				error: false);
			NeedsRestart = true;
		}
		catch (InvalidDataException ex)
		{
			Show(ex.Message, error: true);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Settings restore failed: {ex}");
			Show($"The backup couldn't be restored: {ex.Message}", error: true);
		}
	}

	private void Show(string text, bool error)
	{
		Result = text;
		IsError = error;
	}
}
