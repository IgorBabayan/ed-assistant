using System.IO;
using System.Windows.Input;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Config;

namespace ED.Assistant.Presentation.ViewModels.Shell;

/// <summary>Shell commands the dashboard reuses; set once by <see cref="MainWindowViewModel"/>.</summary>
/// <param name="OpenSettings">Opens the settings dialog.</param>
/// <param name="Import">Imports bio-samples from a journal folder.</param>
/// <param name="PickJournalFolder">Asks for a journal folder; null when cancelled.</param>
public sealed record ShellCommands(ICommand OpenSettings, ICommand Import, Func<Task<string?>> PickJournalFolder);

/// <summary>
/// Journal folder and auto watch state shared by the shell (status bar) and the dashboard
/// (warning banner, quick actions). Commands run on the UI thread.
/// </summary>
public sealed partial class JournalSessionViewModel : BaseViewModel
{
	internal static class Texts
	{
		public const string WatchActive = "Auto watch active";
		public const string WatchInactive = "Auto watch inactive";
		public const string EnableWatch = "Enable Auto Watch";
		public const string DisableWatch = "Disable Auto Watch";
		public const string FolderNotSet = "Journal folder not set";
		public const string FolderSet = "Journal folder set";
	}

	private readonly ISettingsStorage _settingsStorage;
	private readonly IPathFinder _pathFinder;
	private readonly IJournalWatchService _watchService;
	private readonly IJournalLoaderService _journalLoader;

	private ShellCommands? _shell;

	/// <summary>
	/// The journals couldn't be read (missing folder, no journals in it...): the shell shows why.
	/// Raised on the thread that ran the command.
	/// </summary>
	public event Action<string>? LoadFailed;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(AutoWatchActionText))]
	public partial bool IsAutoWatchEnabled { get; private set; }

	[ObservableProperty]
	public partial string WatchStatus { get; private set; } = Texts.WatchInactive;

	/// <summary>Starts true so the warning doesn't flash before the settings are read.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsJournalFolderMissing), nameof(JournalFolderStatus))]
	public partial bool IsJournalFolderConfigured { get; private set; } = true;

	/// <summary>The folder the journal is read from (configured or the game's default).</summary>
	[ObservableProperty]
	public partial string JournalFolder { get; private set; } = string.Empty;

	public bool IsJournalFolderMissing => !IsJournalFolderConfigured;

	public string JournalFolderStatus => IsJournalFolderConfigured ? Texts.FolderSet : Texts.FolderNotSet;

	public string AutoWatchActionText => IsAutoWatchEnabled ? Texts.DisableWatch : Texts.EnableWatch;

	public ICommand? OpenSettingsCommand => _shell?.OpenSettings;

	public ICommand? ImportCommand => _shell?.Import;

	public JournalSessionViewModel(ISettingsStorage settingsStorage, IPathFinder pathFinder,
		IJournalWatchService watchService, IJournalLoaderService journalLoader)
	{
		_settingsStorage = settingsStorage;
		_pathFinder = pathFinder;
		_watchService = watchService;
		_journalLoader = journalLoader;
	}

	public void AttachShell(ShellCommands shell)
	{
		_shell = shell;
		OnPropertyChanged(nameof(OpenSettingsCommand));
		OnPropertyChanged(nameof(ImportCommand));
	}

	/// <summary>Resolves the journal folder and starts or stops the watcher as the settings say.</summary>
	public async Task ApplyAsync(AppSettings settings, CancellationToken cancellationToken = default)
	{
		var folder = string.IsNullOrWhiteSpace(settings.LogFolder) ? _pathFinder.GetPathToLogs() : settings.LogFolder;
		JournalFolder = folder;
		IsJournalFolderConfigured = !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder);

		try
		{
			if (settings.IsAutoWatchEnable)
				await _watchService.StartAsync(folder, cancellationToken);
			else
				await _watchService.StopAsync();

			IsAutoWatchEnabled = settings.IsAutoWatchEnable;
			WatchStatus = IsAutoWatchEnabled ? Texts.WatchActive : Texts.WatchInactive;
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			IsAutoWatchEnabled = false;
			WatchStatus = $"Auto watch failed: {ex.Message}";
		}
	}

	[RelayCommand]
	private async Task RefreshJournal(CancellationToken cancellationToken = default)
	{
		if (await _journalLoader.TryLoadLastLogsAsync(cancellationToken) is { } error)
			LoadFailed?.Invoke(error);
	}

	[RelayCommand]
	private async Task ToggleAutoWatch(CancellationToken cancellationToken = default)
	{
		var configPath = _pathFinder.GetConfigPath();
		var settings = await _settingsStorage.LoadAsync(configPath, cancellationToken);

		settings.IsAutoWatchEnable = !IsAutoWatchEnabled;
		await _settingsStorage.SaveAsync(configPath, settings, cancellationToken);

		await ApplyAsync(settings, cancellationToken);
	}

	[RelayCommand]
	private async Task ChooseJournalFolder(CancellationToken cancellationToken = default)
	{
		if (_shell is null || await _shell.PickJournalFolder() is not { } folder || string.IsNullOrWhiteSpace(folder))
			return;

		var configPath = _pathFinder.GetConfigPath();
		var settings = await _settingsStorage.LoadAsync(configPath, cancellationToken);

		settings.LogFolder = folder;
		await _settingsStorage.SaveAsync(configPath, settings, cancellationToken);

		// Same order as after the settings dialog: stop watching the old folder, read the new one,
		// then watch it if auto watch is on. A folder that can't be read is reported, not thrown:
		// an exception leaving this command closed the app.
		await _watchService.StopAsync();
		string? error;
		try
		{
			error = await _journalLoader.TryLoadLastLogsAsync(cancellationToken);
		}
		finally
		{
			await ApplyAsync(settings, cancellationToken);
		}

		if (error is not null)
			LoadFailed?.Invoke(error);
	}
}
