using ED.Assistant.Application.Updates;
using ED.Assistant.Application.Speech;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.ViewModels.Settings;

namespace ED.Assistant.Tests.Presentation;

/// <summary>The settings window's sidebar pages: General, Voice and Plugins.</summary>
public sealed class SettingsViewModelTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-settings-vm-");
    private readonly PluginsSettingsViewModelTests.FakeShop _shop = new() { IsConfigured = false };

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void OpensOnGeneral()
    {
        var vm = CreateViewModel();

        Assert.True(vm.IsGeneralPage);
        Assert.False(vm.IsVoicePage);
        Assert.False(vm.IsPluginsPage);
        Assert.Equal("General Settings", vm.PageTitle);
        Assert.Equal("Configure journal access, automation, voice, and plugins.", vm.PageSubtitle);
    }

    [Fact]
    public void ShowCommands_SwitchThePage()
    {
        var vm = CreateViewModel();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.ShowVoiceCommand.Execute(null);

        Assert.Equal(SettingsViewModel.VoiceTab, vm.SelectedTabIndex);
        Assert.True(vm.IsVoicePage);
        Assert.False(vm.IsGeneralPage);
        Assert.Equal("Voice Settings", vm.PageTitle);
        Assert.Contains(nameof(SettingsViewModel.IsVoicePage), changed);
        Assert.Contains(nameof(SettingsViewModel.IsGeneralPage), changed);
        Assert.Contains(nameof(SettingsViewModel.PageTitle), changed);
        Assert.Contains(nameof(SettingsViewModel.PageSubtitle), changed);

        vm.ShowPluginsCommand.Execute(null);

        Assert.Equal(SettingsViewModel.PluginsTab, vm.SelectedTabIndex);
        Assert.True(vm.IsPluginsPage);
        Assert.Equal("Plugin Settings", vm.PageTitle);

        vm.ShowGeneralCommand.Execute(null);

        Assert.Equal(SettingsViewModel.GeneralTab, vm.SelectedTabIndex);
        Assert.True(vm.IsGeneralPage);
    }

    [Fact]
    public void UnknownIndex_ShowsGeneral()
    {
        var vm = CreateViewModel();

        vm.SelectedTabIndex = 42;

        Assert.True(vm.IsGeneralPage);
        Assert.False(vm.IsVoicePage);
        Assert.False(vm.IsPluginsPage);
        Assert.Equal("General Settings", vm.PageTitle);
    }

    [Fact]
    public void ShowPlugins_AsksForTheCatalogOnlyWhenTheShopIsConfigured()
    {
        var vm = CreateViewModel();

        vm.ShowPluginsCommand.Execute(null);

        // Local build: no catalog request goes out
        Assert.Equal(0, _shop.CatalogRequests);
    }

    [Fact]
    public void GeneralPage_OffersCheckForUpdates()
    {
        var vm = CreateViewModel(new AppUpdateViewModelTests.FakeUpdates());

        Assert.Equal(AppUpdateViewModel.CheckText, vm.Update.ButtonText);
        Assert.True(vm.IsUpdateSupported);
        Assert.True(vm.Update.UpdateCommand.CanExecute(null));
    }

    // Path, picker and storage services are not used by the page commands
    private SettingsViewModel CreateViewModel(IUpdateService? updates = null)
    {
        var catalog = PluginCatalog.Create(Path.Combine(_folder.FullName, "plugins"));
        var plugins = new PluginsSettingsViewModel(catalog, new PluginInstaller(catalog),
            new PluginsSettingsViewModelTests.FakeUninstaller(), _shop, new PluginsSettingsViewModelTests.FakeRegistry(),
            new PluginsSettingsViewModelTests.FakeDialogs(), new PluginsSettingsViewModelTests.FakePicker(null));
        var voice = new VoiceSettingsViewModel(new SpeechService([], () => new VoiceSettings()));

        return new SettingsViewModel(null!, null!, null!, updates!, plugins, voice);
    }
}
