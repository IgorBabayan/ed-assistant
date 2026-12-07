using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using ED.Assistant.Application.Dialog;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.ViewModels.Plugin;

namespace ED.Assistant.Presentation.ViewModels.Settings;

/// <summary>A plugin offered by the catalog and not installed yet.</summary>
public sealed class PluginShopItemViewModel(PluginShopEntry entry)
{
	public PluginShopEntry Entry { get; } = entry;
	public string Name => Entry.Name;
	public string Version => Entry.Version;
	public string? Description => Entry.Description;
	public bool HasDescription => !string.IsNullOrWhiteSpace(Entry.Description);
}

/// <summary>
/// Settings → Plugins: installed plugins (enable, settings, update, remove), plugins from the catalog
/// published with the latest release, and installing a package from a file. Nothing needs a restart: installs,
/// updates and removals are loaded or unloaded at once (<see cref="IPluginRuntime"/>); enabling and disabling is
/// saved with the Settings dialog and applied when it is saved. Plugins are only ever updated here,
/// with the "Update" button: the background check (<see cref="IPluginUpdateChecker"/>) only announces new
/// versions, and its catalog is shown here as soon as Settings opens. Otherwise the catalog is downloaded
/// when the page is first opened (or refreshed).
/// </summary>
public sealed partial class PluginsSettingsViewModel : ObservableObject, IDisposable
{
	private readonly IPluginCatalog _catalog;
	private readonly IPluginInstaller _installer;
	private readonly IPluginUninstaller _uninstaller;
	private readonly IPluginShop _shop;
	private readonly IPluginRegistry _registry;
	private readonly IDialogService _dialogService;
	private readonly IFolderPickerService _pickerService;
	private readonly IPluginUpdateChecker? _updates;
	private readonly IPluginRuntime? _runtime;
	private PluginShopCatalogResult? _adoptedCheck;

	private Dictionary<string, bool> _savedStates = new(StringComparer.Ordinal);
	private IReadOnlyList<PluginShopEntry>? _shopEntries;
	private CancellationTokenSource? _work;
	private bool _catalogRequested;

	public ObservableCollection<AddonItemViewModel> Installed { get; } = [];

	public ObservableCollection<PluginShopItemViewModel> Available { get; } = [];

	public string Folder => _catalog.Root;

	public bool HasInstalled => Installed.Count > 0;

	/// <summary>One line for the Plugins card of the General page: "4 installed · Explorer, Market Connector".</summary>
	public string Summary => Installed.Count == 0
		? "No plugins installed"
		: $"{Installed.Count} installed · {string.Join(", ", Installed.Select(a => a.Name))}";

	public bool HasAvailable => Available.Count > 0;

	public bool IsShopConfigured => _shop.IsConfigured;

	/// <summary>The catalog was read and offers nothing that isn't installed already.</summary>
	public bool IsCatalogEmpty => _shopEntries is not null && Available.Count == 0;

	public bool HasPendingChanges => Installed.Any(a => a.IsChangePending);

	/// <summary>Toggles wait for Save; only a removal or an update whose folder was locked waits for a restart.</summary>
	public string PendingChangesText => Installed.Any(a => a.RequiresRestart)
		? "Restart ED Assistant to finish removing or updating plugins whose folder was in use."
		: "Plugin changes apply when you save.";

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsIdle), nameof(IsStatusLineVisible))]
	[NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(InstallCommand), nameof(UpdateCommand),
		nameof(InstallFromFileCommand), nameof(ConfirmInstallFromFileCommand))]
	public partial bool IsBusy { get; private set; }

	public bool IsIdle => !IsBusy;

	/// <summary>Download progress, 0–100.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsProgressIndeterminate))]
	public partial double Progress { get; private set; }

	/// <summary>Before the first bytes arrive (catalog, extraction) the bar only shows activity.</summary>
	public bool IsProgressIndeterminate => Progress <= 0;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasStatus), nameof(IsStatusLineVisible))]
	public partial string StatusText { get; private set; } = string.Empty;

	public bool HasStatus => StatusText.Length > 0;

	/// <summary>The result of the last action; while busy the status shows in the progress card instead.</summary>
	public bool IsStatusLineVisible => !IsBusy && HasStatus;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasError))]
	public partial string? ErrorText { get; private set; }

	public bool HasError => ErrorText is not null;

	/// <summary>A package picked from disk, waiting for "Install": it carries no signature.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsConfirmingFile), nameof(PendingFileText))]
	public partial string? PendingFile { get; private set; }

	private string? _pendingFileKey;

	public bool IsConfirmingFile => PendingFile is not null;

	public string PendingFileText => PendingFile is null ? string.Empty
		: $"Install {_pendingFileKey} from {IOPath.GetFileName(PendingFile)}? Packages from files are not verified: only install plugins you trust.";

	public PluginsSettingsViewModel(IPluginCatalog catalog, IPluginInstaller installer, IPluginUninstaller uninstaller,
		IPluginShop shop, IPluginRegistry registry, IDialogService dialogService, IFolderPickerService pickerService,
		IPluginUpdateChecker? updates = null, IPluginRuntime? runtime = null)
	{
		_updates = updates;
		_runtime = runtime;
		_catalog = catalog;
		_installer = installer;
		_uninstaller = uninstaller;
		_shop = shop;
		_registry = registry;
		_dialogService = dialogService;
		_pickerService = pickerService;
	}

	/// <summary>Called each time Settings opens: toggles from a cancelled dialog are discarded.</summary>
	public void Load(AppSettings settings)
	{
		_savedStates = new Dictionary<string, bool>(settings.Addons, StringComparer.Ordinal);
		PendingFile = null;
		ErrorText = null;
		if (!IsBusy)
			StatusText = string.Empty;

		AdoptCheckedCatalog();
		Rebuild(_savedStates);
	}

	/// <summary>Enabled flags to save with Settings.</summary>
	public Dictionary<string, bool> BuildStates()
	{
		var states = new Dictionary<string, bool>(_savedStates, StringComparer.Ordinal);
		foreach (var addon in Installed)
		{
			if (addon.IsRemovalPending)
				states.Remove(addon.Key);
			else
				states[addon.Key] = addon.IsEnabled;
		}

		return states;
	}

	/// <summary>
	/// A catalog read by the background check since the last one taken: its updates show their "Update"
	/// button without another download. A catalog refreshed here later wins until the next check.
	/// </summary>
	private void AdoptCheckedCatalog()
	{
		if (_updates?.Latest is not { } latest || ReferenceEquals(latest, _adoptedCheck) || IsBusy)
			return;

		_adoptedCheck = latest;
		_shopEntries = latest.Plugins;
		_catalogRequested = true;
	}

	/// <summary>Called when the page is shown: the catalog is fetched once per app run, on demand.</summary>
	public void EnsureCatalog()
	{
		if (_catalogRequested || !_shop.IsConfigured)
			return;

		_catalogRequested = true;
		RefreshCommand.Execute(null);
	}

	public void Dispose()
	{
		foreach (var addon in Installed)
			addon.PropertyChanged -= OnAddonChanged;

		_work?.Cancel();
		_work?.Dispose();
	}

	private bool CanRun() => !IsBusy;

	private bool CanRefresh() => !IsBusy && _shop.IsConfigured;

	[RelayCommand(CanExecute = nameof(CanRefresh))]
	private Task Refresh() => RunAsync("Checking for plugins…", async token =>
	{
		var result = await _shop.GetCatalogAsync(token);
		_shopEntries = result.Plugins;
		StatusText = string.Empty;
	});

	[RelayCommand(CanExecute = nameof(CanRun))]
	private Task Install(PluginShopItemViewModel? item) => item is null
		? Task.CompletedTask
		: InstallFromShopAsync(item.Entry);

	[RelayCommand(CanExecute = nameof(CanRun))]
	private Task Update(AddonItemViewModel? addon)
	{
		var entry = addon is null ? null : FindEntry(addon.Key);
		return entry is null ? Task.CompletedTask : InstallFromShopAsync(entry);
	}

	[RelayCommand(CanExecute = nameof(CanRun))]
	private async Task InstallFromFile(Window? owner)
	{
		var path = await _pickerService.PickFileAsync("Install plugin from file", ["*" + PluginPackage.Extension], owner);
		if (path is null)
			return;

		try
		{
			_pendingFileKey = await Task.Run(() => PluginPackage.ReadKey(path));
			ErrorText = null;
			PendingFile = path;
		}
		catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
		{
			ErrorText = ex.Message;
		}
	}

	[RelayCommand(CanExecute = nameof(CanRun))]
	private async Task ConfirmInstallFromFile()
	{
		var path = PendingFile;
		PendingFile = null;
		if (path is null)
			return;

		await RunAsync($"Installing {_pendingFileKey}…", async token =>
			await ApplyInstalledAsync(await _installer.InstallAsync(path, token)));
	}

	[RelayCommand]
	private void CancelInstallFromFile() => PendingFile = null;

	[RelayCommand]
	private void Cancel() => _work?.Cancel();

	[RelayCommand]
	private async Task OpenFolder(Window? owner)
	{
		Directory.CreateDirectory(_catalog.Root);
		await _pickerService.PickFolderAsync("ED Assistant plugins folder", owner, _catalog.Root);
	}

	private Task InstallFromShopAsync(PluginShopEntry entry) => RunAsync($"Downloading {entry.Name}…", async token =>
	{
		var progress = new Progress<double>(fraction => Progress = Math.Clamp(fraction, 0, 1) * 100);
		var package = await _shop.DownloadAsync(entry, progress, token);
		try
		{
			Progress = 0;
			StatusText = $"Installing {entry.Name}…";
			await ApplyInstalledAsync(await _installer.InstallAsync(package, token));
		}
		finally
		{
			TryDelete(package);
		}
	});

	/// <summary>
	/// Loads what was just installed (an update replaces the running version), unless the plugin is turned off.
	/// Not cancellable: once the files are in place, the running plugin must follow them.
	/// </summary>
	private async Task ApplyInstalledAsync(PluginInstallOutcome outcome)
	{
		var plugin = outcome.Plugin;
		var key = plugin.Descriptor.Key;
		var name = plugin.Descriptor.Name;

		if (outcome.Result == PluginInstallResult.PendingRestart)
		{
			StatusText = $"{name} v{plugin.PendingVersion} is installed and replaces the current version after restart (its folder is in use).";
			return;
		}

		var installed = $"{name} v{plugin.Descriptor.Version} is installed";
		if (_runtime is null)
		{
			StatusText = $"{installed}.";
			return;
		}

		// Follows the saved choice: an unsaved toggle is applied with Save, like any other
		if (!IsSavedEnabled(key))
		{
			await _runtime.UnloadAsync(key);
			StatusText = $"{installed}; it is turned off.";
			return;
		}

		StatusText = $"Loading {name}…";
		var status = await _runtime.ReloadAsync(key);
		StatusText = status == PluginLoadStatus.Loaded
			? $"{installed} and running."
			: $"{installed} but failed to load: {_catalog.Installed.FirstOrDefault(p => p.Descriptor.Key == key)?.Error}";
	}

	private bool IsSavedEnabled(string key) => !_savedStates.TryGetValue(key, out var enabled) || enabled;

	private async Task RunAsync(string status, Func<CancellationToken, Task> work)
	{
		_work?.Dispose();
		var cancellation = _work = new CancellationTokenSource();

		IsBusy = true;
		ErrorText = null;
		Progress = 0;
		StatusText = status;
		try
		{
			await work(cancellation.Token);
		}
		catch (OperationCanceledException)
		{
			StatusText = "Cancelled.";
		}
		catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
			                           or UnauthorizedAccessException or InvalidOperationException)
		{
			Trace.WriteLine($"Plugins: '{status}' failed: {ex}");
			StatusText = string.Empty;
			ErrorText = ex.Message;
		}
		finally
		{
			IsBusy = false;
			Progress = 0;
			Rebuild(CurrentStates());
		}
	}

	// Unsaved toggles survive a rebuild after an install, so it can't undo what the user just changed
	private Dictionary<string, bool> CurrentStates()
	{
		var states = new Dictionary<string, bool>(_savedStates, StringComparer.Ordinal);
		foreach (var addon in Installed)
			states[addon.Key] = addon.IsEnabled;

		return states;
	}

	private void Rebuild(IReadOnlyDictionary<string, bool> states)
	{
		foreach (var addon in Installed)
			addon.PropertyChanged -= OnAddonChanged;

		Installed.Clear();
		foreach (var plugin in _catalog.Installed)
		{
			var key = plugin.Descriptor.Key;
			var item = new AddonItemViewModel(plugin, !states.TryGetValue(key, out var enabled) || enabled,
				_registry.HasSettings(key), RemoveAsync, OpenSettingsAsync)
			{
				UpdateVersion = FindUpdate(plugin)
			};

			item.PropertyChanged += OnAddonChanged;
			Installed.Add(item);
		}

		Available.Clear();
		foreach (var entry in (_shopEntries ?? []).OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
		{
			// The Windows voice on Linux, for example
			if (!entry.SupportsCurrentPlatform)
				continue;

			if (_catalog.Installed.Any(p => string.Equals(p.Descriptor.Key, entry.Id, StringComparison.OrdinalIgnoreCase)))
				continue;

			Available.Add(new PluginShopItemViewModel(entry));
		}

		OnPropertyChanged(nameof(HasInstalled));
		OnPropertyChanged(nameof(Summary));
		OnPropertyChanged(nameof(HasAvailable));
		OnPropertyChanged(nameof(IsCatalogEmpty));
		NotifyPendingChanges();
	}

	private void NotifyPendingChanges()
	{
		OnPropertyChanged(nameof(HasPendingChanges));
		OnPropertyChanged(nameof(PendingChangesText));
	}

	private string? FindUpdate(InstalledPlugin plugin)
	{
		if (plugin.IsRemovalPending || FindEntry(plugin.Descriptor.Key) is not { } entry)
			return null;

		var current = ParseVersion(plugin.PendingVersion ?? plugin.Descriptor.Version);
		var offered = ParseVersion(entry.Version);
		return offered is not null && (current is null || offered > current) ? entry.Version : null;
	}

	private PluginShopEntry? FindEntry(string key) => _shopEntries?.FirstOrDefault(e =>
		e.SupportsCurrentPlatform && string.Equals(e.Id, key, StringComparison.OrdinalIgnoreCase));

	/// <summary>"1.2.0", "1.2.0-beta" and "1.2.0+abc" all compare as 1.2.0.</summary>
	internal static Version? ParseVersion(string? value) => PluginVersions.Parse(value);

	// Saves on its own, independent of the Settings dialog's Save / Cancel
	private async Task OpenSettingsAsync(AddonItemViewModel item)
	{
		using var dialog = new PluginSettingsDialogViewModel(_registry);
		try
		{
			await dialog.InitializeAsync(item.Plugin);
			await _dialogService.ShowDialogAsync<PluginSettingsDialogViewModel, bool>(dialog);
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Opening settings of plugin '{item.Key}' failed: {ex}");
		}
	}

	private async Task RemoveAsync(AddonItemViewModel item)
	{
		try
		{
			var result = await _uninstaller.RemoveAsync(item.Plugin);

			// The plugin is gone (or will be), so its enabled flag shouldn't stay in settings
			_savedStates.Remove(item.Key);

			if (result == PluginRemovalResult.Removed)
			{
				item.PropertyChanged -= OnAddonChanged;
				Installed.Remove(item);
				// It may be offered by the catalog again
				Rebuild(CurrentStates());
			}
			else
			{
				item.IsRemovalPending = true;
			}
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Removing plugin '{item.Key}' failed: {ex}");
			item.RemoveError = ex.Message;
		}

		OnPropertyChanged(nameof(HasInstalled));
		OnPropertyChanged(nameof(Summary));
		NotifyPendingChanges();
	}

	private void OnAddonChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (e.PropertyName is nameof(AddonItemViewModel.IsEnabled) or nameof(AddonItemViewModel.IsRemovalPending))
			NotifyPendingChanges();
	}

	private static void TryDelete(string path)
	{
		try
		{
			File.Delete(path);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			Trace.WriteLine($"Downloaded plugin package '{path}' could not be deleted: {ex.Message}");
		}
	}
}
