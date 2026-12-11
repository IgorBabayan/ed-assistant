using System.Diagnostics;
using ED.Assistant.Application.Updates;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Settings;

public enum AppUpdateState
{
	/// <summary>Nothing checked yet.</summary>
	Idle,
	Checking,
	UpToDate,
	/// <summary>A newer release was found: the button installs it.</summary>
	Available,
	Installing,
	/// <summary>The check failed: the button checks again.</summary>
	Failed
}

/// <summary>
/// Settings → General → "Check for updates". One button: it checks GitHub for a newer release and,
/// once one is found, turns into "Download and install". Nothing runs until the user clicks,
/// so opening Settings costs no network request.
/// </summary>
public sealed partial class AppUpdateViewModel(IUpdateService updates) : ObservableObject
{
	public const string CheckText = "Check for updates";
	public const string InstallText = "Download and install";

	/// <summary>The release the next click installs; kept so the install doesn't ask GitHub again.</summary>
	private UpdateRelease? _release;

	private string? _error;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(ButtonText), nameof(ButtonIcon), nameof(StatusText), nameof(IsBusy),
		nameof(HasUpdate))]
	[NotifyCanExecuteChangedFor(nameof(UpdateCommand))]
	public partial AppUpdateState State { get; private set; }

	public bool IsSupported => updates.IsSupported;

	public bool IsBusy => State is AppUpdateState.Checking or AppUpdateState.Installing;

	public bool HasUpdate => State is AppUpdateState.Available or AppUpdateState.Installing;

	public Version? AvailableVersion => _release?.Version;

	public string ButtonText => State switch
	{
		AppUpdateState.Checking => "Checking…",
		AppUpdateState.Available => InstallText,
		AppUpdateState.Installing => "Installing…",
		_ => CheckText
	};

	public MaterialIconKind ButtonIcon => HasUpdate ? MaterialIconKind.Download : MaterialIconKind.Refresh;

	public string StatusText => !updates.IsSupported
		? "Updates are only available in release builds"
		: State switch
		{
			AppUpdateState.Checking => "Checking for updates…",
			AppUpdateState.UpToDate => $"You're up to date (v{updates.CurrentVersion})",
			AppUpdateState.Available => $"v{_release!.Version} is available (current: v{updates.CurrentVersion})",
			AppUpdateState.Installing => $"Downloading v{_release!.Version}…",
			AppUpdateState.Failed => $"Update failed: {_error}",
			_ => $"Current version: v{updates.CurrentVersion}"
		};

	[RelayCommand(CanExecute = nameof(CanUpdate))]
	private Task Update() => State == AppUpdateState.Available ? InstallAsync() : CheckAsync();

	private bool CanUpdate() => updates.IsSupported && !IsBusy;

	private async Task CheckAsync()
	{
		State = AppUpdateState.Checking;
		try
		{
			_release = await updates.FindNewerReleaseAsync();
			State = _release is null ? AppUpdateState.UpToDate : AppUpdateState.Available;
		}
		catch (Exception ex)
		{
			// Offline, rate limited...: say so and let the user retry
			Trace.WriteLine($"Update check failed: {ex}");
			_release = null;
			_error = ex.Message;
			State = AppUpdateState.Failed;
		}
	}

	private async Task InstallAsync()
	{
		State = AppUpdateState.Installing;

		// The service reports its own problems as toasts and never throws. On success the app shuts down;
		// otherwise the release stays on offer so the user can try again.
		if (!await updates.InstallAsync(_release!))
			State = AppUpdateState.Available;
	}
}
