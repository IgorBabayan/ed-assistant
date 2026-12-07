using ED.Assistant.Application.Dialog;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.ViewModels;
using ED.Assistant.Presentation.ViewModels.Plugin;
using ED.Assistant.Presentation.ViewModels.Settings;
using ED.Assistant.Tests.Plugins;
using Avalonia.Controls;

namespace ED.Assistant.Tests.Presentation;

public sealed class PluginsSettingsViewModelTests : IDisposable
{
    private const string NewKey = "ED.Assistant.Plugins.Voice";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-plugins-vm-");
    private readonly FakeShop _shop = new();
    private PluginRuntime? _runtime;
    // What a plugin folder holds when the runtime loads it (no assembly is loaded in these tests)
    private Func<string, IReadOnlyList<IPlugin>> _plugins = key => [new TestPlugin(key)];

    private string Root => Path.Combine(_folder.FullName, "plugins");

    public void Dispose()
    {
        _runtime?.Dispose();
        _folder.Delete(recursive: true);
    }

    [Fact]
    public void Load_ListsInstalledPluginsWithTheirSavedState()
    {
        PluginTestFiles.CreateInstalledPlugin(Root);
        using var vm = CreateViewModel(out _);

        vm.Load(new AppSettings { Addons = { [PluginTestFiles.Key] = false } });

        var addon = Assert.Single(vm.Installed);
        Assert.Equal(PluginTestFiles.Key, addon.Key);
        Assert.False(addon.IsEnabled);
        Assert.True(vm.HasInstalled);
    }

    [Fact]
    public void Summary_ListsTheInstalledPlugins()
    {
        PluginTestFiles.CreateInstalledPlugin(Root);
        using var vm = CreateViewModel(out _);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.Load(new AppSettings());

        Assert.Equal($"1 installed · {vm.Installed[0].Name}", vm.Summary);
        Assert.Contains(nameof(PluginsSettingsViewModel.Summary), changed);
    }

    [Fact]
    public void Summary_WithoutPlugins()
    {
        using var vm = CreateViewModel(out _);

        vm.Load(new AppSettings());

        Assert.Equal("No plugins installed", vm.Summary);
    }

    [Fact]
    public void BuildStates_KeepsStatesOfOtherPluginsAndTheNewToggles()
    {
        PluginTestFiles.CreateInstalledPlugin(Root);
        using var vm = CreateViewModel(out _);
        vm.Load(new AppSettings { Addons = { ["Uninstalled.Elsewhere"] = false } });

        vm.Installed[0].IsEnabled = false;
        var states = vm.BuildStates();

        Assert.False(states[PluginTestFiles.Key]);
        Assert.False(states["Uninstalled.Elsewhere"]);
    }

    [Fact]
    public void EnsureCatalog_WhenTheShopIsNotConfigured_DoesNothing()
    {
        _shop.IsConfigured = false;
        using var vm = CreateViewModel(out _);
        vm.Load(new AppSettings());

        vm.EnsureCatalog();

        Assert.Equal(0, _shop.CatalogRequests);
        Assert.False(vm.IsShopConfigured);
        Assert.False(vm.IsCatalogEmpty);
    }

    [Fact]
    public async Task EnsureCatalog_FetchesOnce_AndOffersOnlyPluginsForThisSystemThatAreNotInstalled()
    {
        PluginTestFiles.CreateInstalledPlugin(Root);
        _shop.Entries =
        [
            Entry(NewKey, "Voice", [PluginShopCatalog.CurrentPlatform]),
            Entry("ED.Assistant.Plugins.Elsewhere", "Other OS", [OtherPlatform]),
            Entry(PluginTestFiles.Key, "Installed", null, version: "2.0.0")
        ];
        using var vm = CreateViewModel(out _);
        vm.Load(new AppSettings());

        vm.EnsureCatalog();
        await (vm.RefreshCommand.ExecutionTask ?? Task.CompletedTask);
        vm.EnsureCatalog();

        Assert.Equal(1, _shop.CatalogRequests);
        Assert.Equal(NewKey, Assert.Single(vm.Available).Entry.Id);
        // The installed plugin's version can't be read from the test dll: any catalog version is newer
        var installed = Assert.Single(vm.Installed);
        Assert.True(installed.HasUpdate);
        Assert.Equal("Update to v2.0.0", installed.UpdateText);
        Assert.False(vm.HasError);
    }

    [Fact]
    public void Load_ShowsTheUpdatesOfTheBackgroundCheck_WithoutDownloadingTheCatalogAgain()
    {
        PluginTestFiles.CreateInstalledPlugin(Root);
        var check = new FakeUpdateChecker { Latest = new PluginShopCatalogResult([Entry(PluginTestFiles.Key, "Installed", null, version: "2.0.0")], true) };
        using var vm = CreateViewModel(out _, updates: check);

        vm.Load(new AppSettings());
        vm.EnsureCatalog();

        // Updated only with the button: the check installs nothing, the page shows the version it found
        Assert.Equal("Update to v2.0.0", Assert.Single(vm.Installed).UpdateText);
        Assert.Equal(0, _shop.CatalogRequests);
    }

    [Fact]
    public async Task ARefreshedCatalog_WinsUntilTheNextBackgroundCheck()
    {
        PluginTestFiles.CreateInstalledPlugin(Root);
        var check = new FakeUpdateChecker { Latest = new PluginShopCatalogResult([Entry(PluginTestFiles.Key, "Installed", null, version: "2.0.0")], true) };
        using var vm = CreateViewModel(out _, updates: check);
        vm.Load(new AppSettings());

        _shop.Entries = [Entry(PluginTestFiles.Key, "Installed", null, version: "3.0.0")];
        await vm.RefreshCommand.ExecuteAsync(null);
        vm.Load(new AppSettings());
        Assert.Equal("Update to v3.0.0", Assert.Single(vm.Installed).UpdateText);

        check.Latest = new PluginShopCatalogResult([Entry(PluginTestFiles.Key, "Installed", null, version: "4.0.0")], true);
        vm.Load(new AppSettings());
        Assert.Equal("Update to v4.0.0", Assert.Single(vm.Installed).UpdateText);
    }

    [Fact]
    public async Task Refresh_Failure_IsShownAndLeavesTheListsUsable()
    {
        _shop.Failure = new InvalidDataException("The plugin catalog signature is missing or invalid.");
        using var vm = CreateViewModel(out _);
        vm.Load(new AppSettings());

        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.True(vm.HasError);
        Assert.Equal("The plugin catalog signature is missing or invalid.", vm.ErrorText);
        Assert.False(vm.IsBusy);
        Assert.Empty(vm.Available);
    }

    [Fact]
    public async Task Install_FromTheCatalog_InstallsAndRunsItWithoutARestart()
    {
        _shop.Entries = [Entry(NewKey, "Voice", null)];
        _shop.Package = PluginTestFiles.CreatePackage(Directory.CreateDirectory(Path.Combine(_folder.FullName, "dl")).FullName,
            key: NewKey);
        using var vm = CreateViewModel(out var catalog);
        vm.Load(new AppSettings());
        await vm.RefreshCommand.ExecuteAsync(null);

        await vm.InstallCommand.ExecuteAsync(Assert.Single(vm.Available));

        Assert.False(vm.HasError, vm.ErrorText);
        Assert.Equal(NewKey, Assert.Single(catalog.Installed).Descriptor.Key);
        var addon = Assert.Single(vm.Installed);
        Assert.True(addon.IsEnabled);
        Assert.Equal("Loaded", addon.Status);
        Assert.False(vm.HasPendingChanges);
        Assert.True(_runtime!.IsActive(NewKey));
        Assert.Empty(vm.Available);
        Assert.Contains("installed and running", vm.StatusText);
        // The downloaded package is not kept
        Assert.False(File.Exists(_shop.Package));
    }

    [Fact]
    public async Task Install_APluginTurnedOffInSettings_IsNotLoaded()
    {
        var package = PluginTestFiles.CreatePackage(_folder.FullName, key: NewKey);
        using var vm = CreateViewModel(out _, pickedFile: package);
        vm.Load(new AppSettings { Addons = { [NewKey] = false } });

        await vm.InstallFromFileCommand.ExecuteAsync(null);
        await vm.ConfirmInstallFromFileCommand.ExecuteAsync(null);

        Assert.False(_runtime!.IsActive(NewKey));
        Assert.Contains("turned off", vm.StatusText);
        var addon = Assert.Single(vm.Installed);
        Assert.False(addon.IsEnabled);
        Assert.Equal("Disabled", addon.Status);
    }

    [Fact]
    public async Task Install_AnUpdateOfARunningPlugin_ReplacesTheRunningVersion()
    {
        PluginTestFiles.CreateInstalledPlugin(Root, key: NewKey);
        var package = PluginTestFiles.CreatePackage(_folder.FullName, key: NewKey);
        using var vm = CreateViewModel(out _, pickedFile: package);
        vm.Load(new AppSettings());
        await _runtime!.LoadAsync(NewKey);
        var running = Assert.Single(_runtime.Active);

        await vm.InstallFromFileCommand.ExecuteAsync(null);
        await vm.ConfirmInstallFromFileCommand.ExecuteAsync(null);

        Assert.NotSame(running, Assert.Single(_runtime.Active));
        Assert.Equal("Loaded", Assert.Single(vm.Installed).Status);
        Assert.Contains("installed and running", vm.StatusText);
    }

    [Fact]
    public async Task Install_APluginThatFailsToLoad_SaysWhy()
    {
        _plugins = _ => [];
        var package = PluginTestFiles.CreatePackage(_folder.FullName, key: NewKey);
        using var vm = CreateViewModel(out _, pickedFile: package);
        vm.Load(new AppSettings());

        await vm.InstallFromFileCommand.ExecuteAsync(null);
        await vm.ConfirmInstallFromFileCommand.ExecuteAsync(null);

        Assert.Contains("failed to load: No IPlugin implementation found.", vm.StatusText);
        Assert.True(Assert.Single(vm.Installed).HasError);
    }

    [Fact]
    public async Task Toggles_AreAppliedWhenSettingsIsSaved_NotAfterARestart()
    {
        PluginTestFiles.CreateInstalledPlugin(Root);
        using var vm = CreateViewModel(out _);
        await _runtime!.LoadAsync(PluginTestFiles.Key);
        vm.Load(new AppSettings());
        var addon = Assert.Single(vm.Installed);
        Assert.Equal("Loaded", addon.Status);
        Assert.False(vm.HasPendingChanges);

        addon.IsEnabled = false;

        Assert.Equal("Unloads when you save", addon.Status);
        Assert.True(addon.IsChangePending);
        Assert.False(addon.RequiresRestart);
        Assert.True(vm.HasPendingChanges);
        Assert.Equal("Plugin changes apply when you save.", vm.PendingChangesText);
    }

    [Fact]
    public void PendingChangesText_ARemovalWaitingForTheNextStart_AsksForARestart()
    {
        PluginTestFiles.CreateInstalledPlugin(Root);
        using var vm = CreateViewModel(out var catalog);
        Assert.Single(catalog.Installed).IsRemovalPending = true;

        vm.Load(new AppSettings());

        Assert.True(Assert.Single(vm.Installed).RequiresRestart);
        Assert.True(vm.HasPendingChanges);
        Assert.Contains("Restart ED Assistant", vm.PendingChangesText);
    }

    [Fact]
    public async Task InstallFromFile_AsksBeforeInstallingAnUnverifiedPackage()
    {
        var package = PluginTestFiles.CreatePackage(_folder.FullName, key: NewKey);
        using var vm = CreateViewModel(out var catalog, pickedFile: package);
        vm.Load(new AppSettings());

        await vm.InstallFromFileCommand.ExecuteAsync(null);

        Assert.True(vm.IsConfirmingFile);
        Assert.Contains(NewKey, vm.PendingFileText);
        Assert.Empty(catalog.Installed);

        await vm.ConfirmInstallFromFileCommand.ExecuteAsync(null);

        Assert.False(vm.IsConfirmingFile);
        Assert.Equal(NewKey, Assert.Single(vm.Installed).Key);
        // A package picked from disk is the user's file: it stays where it was
        Assert.True(File.Exists(package));
    }

    [Fact]
    public async Task InstallFromFile_InvalidPackage_ShowsTheError()
    {
        var file = Path.Combine(_folder.FullName, "broken.zip");
        File.WriteAllText(file, "not a zip");
        using var vm = CreateViewModel(out _, pickedFile: file);
        vm.Load(new AppSettings());

        await vm.InstallFromFileCommand.ExecuteAsync(null);

        Assert.False(vm.IsConfirmingFile);
        Assert.True(vm.HasError);
    }

    [Theory]
    [InlineData("1.2.0", "1.2.0")]
    [InlineData("v1.2.0", "1.2.0")]
    [InlineData("1.2.0-beta.1", "1.2.0")]
    [InlineData("1.2.0+abc123", "1.2.0")]
    [InlineData("—", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseVersion(string? value, string? expected)
        => Assert.Equal(expected is null ? null : Version.Parse(expected), PluginsSettingsViewModel.ParseVersion(value));

    private static string OtherPlatform => PluginShopCatalog.CurrentPlatform == "linux" ? "windows" : "linux";

    private PluginsSettingsViewModel CreateViewModel(out PluginCatalog catalog, string? pickedFile = null,
        IPluginUpdateChecker? updates = null)
    {
        catalog = PluginCatalog.Create(Root);
        _runtime = RuntimeTestPlugins.CreateRuntime(catalog, key => _plugins(key));
        return new PluginsSettingsViewModel(catalog, new PluginInstaller(catalog), new FakeUninstaller(), _shop,
            new FakeRegistry(), new FakeDialogs(), new FakePicker(pickedFile), updates, _runtime);
    }

    private sealed class FakeUpdateChecker : IPluginUpdateChecker
    {
        public PluginShopCatalogResult? Latest { get; set; }

        public Task<IReadOnlyList<PluginUpdate>> CheckAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<PluginUpdate>>([]);
    }

    private static PluginShopEntry Entry(string id, string name, List<string>? platforms, string version = "1.0.0") => new()
    {
        Id = id,
        Name = name,
        Version = version,
        Platforms = platforms,
        Package = id + ".zip",
        Size = 1,
        Sha256 = new string('a', 64)
    };

    internal sealed class FakeShop : IPluginShop
    {
        public bool IsConfigured { get; set; } = true;
        public List<PluginShopEntry> Entries { get; set; } = [];
        public Exception? Failure { get; set; }
        public string? Package { get; set; }
        public int CatalogRequests { get; private set; }

        public Task<PluginShopCatalogResult> GetCatalogAsync(CancellationToken cancellationToken = default)
        {
            CatalogRequests++;
            return Failure is not null
                ? Task.FromException<PluginShopCatalogResult>(Failure)
                : Task.FromResult(new PluginShopCatalogResult(Entries, SignatureVerified: true));
        }

        public Task<string> DownloadAsync(PluginShopEntry entry, IProgress<double>? progress,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Package ?? throw new InvalidOperationException("No package"));
    }

    internal sealed class FakeUninstaller : IPluginUninstaller
    {
        public Task<PluginRemovalResult> RemoveAsync(InstalledPlugin plugin, CancellationToken cancellationToken = default)
            => Task.FromResult(PluginRemovalResult.PendingRestart);

        public void CompletePendingRemovals()
        {
        }
    }

    internal sealed class FakeRegistry : IPluginRegistry
    {
        public IReadOnlyList<PluginPageHostViewModel> Pages => [];

        public event EventHandler? PagesChanged
        {
            add { }
            remove { }
        }

        public bool HasSettings(string pluginDirectory) => false;
        public PluginSettingsSession CreateSettingsSession(string pluginDirectory) => PluginSettingsSession.Empty;
    }

    internal sealed class FakeDialogs : IDialogService
    {
        public Task<TResult?> ShowDialogAsync<TViewModel, TResult>(TViewModel viewModel) where TViewModel : BaseViewModel
            => Task.FromResult(default(TResult));
    }

    internal sealed class FakePicker(string? file) : IFolderPickerService
    {
        public Task<string?> PickFolderAsync(string title, Window? owner = null, string? startFolder = null)
            => Task.FromResult<string?>(null);

        public Task<string?> PickFileAsync(string title, IReadOnlyList<string> patterns, Window? owner = null)
            => Task.FromResult(file);
    }
}
