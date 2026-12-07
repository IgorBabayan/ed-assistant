using ED.Assistant.Plugins;

public sealed partial class AddonItemViewModel : ObservableObject
{
	private readonly PluginLoadStatus _loadStatus;
	private readonly string? _error;
	private readonly Func<AddonItemViewModel, Task> _remove;
	private readonly Func<AddonItemViewModel, Task> _openSettings;
	private readonly bool _hasSettings;

	public InstalledPlugin Plugin { get; }
	public string Key { get; }
	public string Name { get; }
	public string Version { get; }
	public string? Description { get; }
	public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Status), nameof(IsChangePending), nameof(HasError))]
	public partial bool IsEnabled { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Status), nameof(IsChangePending), nameof(RequiresRestart), nameof(HasError), nameof(CanRemove),
		nameof(CanOpenSettings), nameof(IsSettingsButtonVisible), nameof(HasUpdate))]
	public partial bool IsRemovalPending { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsSettingsButtonVisible))]
	public partial bool IsConfirmingRemove { get; set; }

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(Status), nameof(HasError))]
	public partial string? RemoveError { get; set; }

	/// <summary>A newer version offered by the plugin catalog, or null.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasUpdate), nameof(UpdateText))]
	public partial string? UpdateVersion { get; set; }

	public bool HasUpdate => UpdateVersion is not null && !IsRemovalPending;

	public string UpdateText => $"Update to v{UpdateVersion}";

	/// <summary>An installed update that replaces the running version on the next start.</summary>
	public string? PendingVersion { get; }

	public bool IsUpdatePending => PendingVersion is not null;

	public bool CanRemove => !IsRemovalPending;

	/// <summary>Only a loaded addon can show its settings pages.</summary>
	public bool CanOpenSettings => _hasSettings && !IsRemovalPending;

	// Hidden while "Delete with data?" is shown, to leave room for it
	public bool IsSettingsButtonVisible => CanOpenSettings && !IsConfirmingRemove;

	/// <summary>
	/// A removal or an update that waits for the next start: only when the plugin's folder was locked by another
	/// program. Everything else (install, update, enable, disable, remove) applies while the app runs.
	/// </summary>
	public bool RequiresRestart => IsRemovalPending || IsUpdatePending;

	/// <summary>The toggle differs from what runs now: applied when Settings is saved.</summary>
	public bool IsToggleUnsaved => _loadStatus != PluginLoadStatus.Failed && IsEnabled != (_loadStatus == PluginLoadStatus.Loaded);

	/// <summary>Shown as pending: waits for Save, or for the next start.</summary>
	public bool IsChangePending => RequiresRestart || IsToggleUnsaved;

	public bool HasError => RemoveError is not null ||
		(!IsRemovalPending && IsEnabled && _loadStatus == PluginLoadStatus.Failed);

	public string Status =>
		RemoveError is not null ? $"Remove failed: {RemoveError}"
		: IsRemovalPending ? "Will be removed after restart"
		: IsUpdatePending ? $"Updates to v{PendingVersion} after restart"
		: (IsEnabled, _loadStatus) switch
		{
			(true, PluginLoadStatus.Loaded) => "Loaded",
			(true, PluginLoadStatus.Failed) => $"Failed to load: {_error}",
			(true, _) => "Loads when you save",
			(false, PluginLoadStatus.Loaded) => "Unloads when you save",
			_ => "Disabled"
		};

	public AddonItemViewModel(InstalledPlugin plugin, bool isEnabled, bool hasSettings,
		Func<AddonItemViewModel, Task> remove, Func<AddonItemViewModel, Task> openSettings)
	{
		Plugin = plugin;
		Key = plugin.Descriptor.Key;
		Name = plugin.Descriptor.Name;
		Version = plugin.Descriptor.Version;
		Description = plugin.Descriptor.Description;
		_loadStatus = plugin.Status;
		_error = plugin.Error;
		_remove = remove;
		_openSettings = openSettings;
		_hasSettings = hasSettings;
		IsEnabled = isEnabled;
		IsRemovalPending = plugin.IsRemovalPending;
		PendingVersion = plugin.PendingVersion;
	}

	[RelayCommand]
	private Task OpenSettings() => _openSettings(this);

	[RelayCommand]
	private void RequestRemove()
	{
		RemoveError = null;
		IsConfirmingRemove = true;
	}

	[RelayCommand]
	private void CancelRemove() => IsConfirmingRemove = false;

	// AsyncRelayCommand: disabled while running, so a double click can't start two removals
	[RelayCommand]
	private async Task ConfirmRemove()
	{
		IsConfirmingRemove = false;
		await _remove(this);
	}
}