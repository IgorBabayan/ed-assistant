using ED.Assistant.Plugins;
using ED.Assistant.Presentation.ViewModels.Plugin;
using ED.Assistant.Tests.Plugins;
using Microsoft.Extensions.DependencyInjection;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Pages and settings pages follow the plugins loaded and unloaded while the app runs.</summary>
public sealed class PluginRegistryTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-registry-");
    private readonly ServiceProvider _host = new ServiceCollection().BuildServiceProvider();

    private string Root => Path.Combine(_folder.FullName, "plugins");

    public void Dispose()
    {
        _host.Dispose();
        _folder.Delete(recursive: true);
    }

    [Fact]
    public async Task HasSettings_OnlyWhileThePluginRuns()
    {
        CreateInstalledPlugin(Root);
        var plugin = new TestPlugin("sample", (s, _) => s.AddTransient<FakeSettingsViewModel>());
        plugin.SettingsPages.Add(new PluginSettingsPage("Sample", typeof(FakeSettingsViewModel),
            () => throw new InvalidOperationException("no view in tests")));
        using var runtime = RuntimeTestPlugins.CreateRuntime(PluginCatalog.Create(Root), _ => [plugin]);
        using var registry = new PluginRegistry(runtime, _host);

        Assert.False(registry.HasSettings(Key));
        Assert.Same(PluginSettingsSession.Empty, registry.CreateSettingsSession(Key));

        await runtime.LoadAsync(Key);
        Assert.True(registry.HasSettings(Key));
        using (var session = registry.CreateSettingsSession(Key))
        {
            // A page whose view can't be created is skipped, the dialog still opens
            Assert.NotSame(PluginSettingsSession.Empty, session);
            Assert.Empty(session.Tabs);
        }

        await runtime.UnloadAsync(Key);
        Assert.False(registry.HasSettings(Key));
    }

    [Fact]
    public async Task PagesChanged_IsRaisedWhenAPluginIsLoadedOrUnloaded()
    {
        CreateInstalledPlugin(Root);
        using var runtime = RuntimeTestPlugins.CreateRuntime(PluginCatalog.Create(Root), _ => [new TestPlugin("sample")]);
        using var registry = new PluginRegistry(runtime, _host);
        Assert.Empty(registry.Pages);
        var changes = 0;
        registry.PagesChanged += (_, _) => changes++;

        await runtime.LoadAsync(Key);
        Assert.Equal(1, changes);
        Assert.Empty(registry.Pages); // this plugin has no pages

        await runtime.UnloadAsync(Key);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task Dispose_StopsFollowingThePlugins()
    {
        CreateInstalledPlugin(Root);
        using var runtime = RuntimeTestPlugins.CreateRuntime(PluginCatalog.Create(Root), _ => [new TestPlugin("sample")]);
        var registry = new PluginRegistry(runtime, _host);
        var changes = 0;
        registry.PagesChanged += (_, _) => changes++;

        registry.Dispose();
        await runtime.LoadAsync(Key);

        Assert.Equal(0, changes);
    }

    private sealed class FakeSettingsViewModel : IPluginSettingsViewModel
    {
        public Task LoadAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
