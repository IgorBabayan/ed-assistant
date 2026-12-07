using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;
using Microsoft.Extensions.DependencyInjection;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;
using static ED.Assistant.Tests.Plugins.RuntimeTestPlugins;

namespace ED.Assistant.Tests.Plugins;

/// <summary>Plugins are loaded and unloaded while the app runs: no restart after install, update, toggle or removal.</summary>
public sealed class PluginRuntimeTests : IDisposable
{
    private const string Other = "ED.Assistant.Plugins.Other";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-runtime-");

    private string Root => Path.Combine(_folder.FullName, "plugins");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task LoadAsync_RunsThePlugin_StartsItsBackgroundServices_AndTellsTheListeners()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        var service = new TestBackgroundService();
        using var runtime = CreateRuntime(catalog, _ => [new TestPlugin("sample",
            (s, _) => s.AddSingleton<IPluginBackgroundService>(_ => service))]);
        var changes = 0;
        runtime.Changed += (_, _) => changes++;

        var status = await runtime.LoadAsync(Key);

        Assert.Equal(PluginLoadStatus.Loaded, status);
        Assert.Equal(PluginLoadStatus.Loaded, Assert.Single(catalog.Installed).Status);
        Assert.True(runtime.IsActive(Key));
        Assert.Equal(Key, Assert.Single(runtime.Active).Key);
        Assert.Equal(1, changes);
        await service.WaitStartedAsync();

        // Loading a running plugin again changes nothing
        Assert.Equal(PluginLoadStatus.Loaded, await runtime.LoadAsync(Key));
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task UnloadAsync_TellsTheListenersFirst_ThenStopsAndDisposesThePluginsServices()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        var service = new TestBackgroundService();
        using var runtime = CreateRuntime(catalog, _ => [new TestPlugin("sample",
            (s, _) => s.AddSingleton<IPluginBackgroundService>(_ => service))]);
        await runtime.LoadAsync(Key);
        await service.WaitStartedAsync();

        bool? disposedWhenToldToLetGo = null;
        runtime.Changed += (_, _) => disposedWhenToldToLetGo = service.IsDisposed;

        await runtime.UnloadAsync(Key);

        Assert.False(disposedWhenToldToLetGo);
        Assert.True(service.WasCancelled);
        Assert.True(service.IsDisposed);
        Assert.False(runtime.IsActive(Key));
        Assert.Empty(runtime.Active);
        Assert.Equal(PluginLoadStatus.Disabled, Assert.Single(catalog.Installed).Status);
    }

    [Fact]
    public async Task PluginServices_GetTheHostAndItsVoice()
    {
        CreateInstalledPlugin(Root);
        var host = new FakePluginHost();
        using var runtime = CreateRuntime(PluginCatalog.Create(Root),
            _ => [new TestPlugin("sample", (s, _) => s.AddSingleton<NeedsHost>())], host);

        await runtime.LoadAsync(Key);

        var resolved = Assert.Single(runtime.GetServices<NeedsHost>());
        Assert.Same(host, resolved.Host);
        // The host's voice: nothing to say without one, but the plugin is created and doesn't throw
        Assert.False(resolved.Speech.IsEnabled);
        resolved.Speech.Say("hello");
    }

    [Fact]
    public async Task UnloadAsync_DoesNotDisposeTheHost()
    {
        CreateInstalledPlugin(Root);
        var host = new DisposableHost();
        using var runtime = CreateRuntime(PluginCatalog.Create(Root),
            _ => [new TestPlugin("sample", (s, _) => s.AddSingleton<NeedsHost>())], host);
        await runtime.LoadAsync(Key);
        Assert.Single(runtime.GetServices<NeedsHost>());

        await runtime.UnloadAsync(Key);

        Assert.False(host.IsDisposed);
    }

    [Fact]
    public async Task LoadAsync_ConfigureServicesThrows_MarksThePluginFailed()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        using var runtime = CreateRuntime(catalog,
            _ => [new TestPlugin("sample", (_, _) => throw new InvalidOperationException("broken plugin"))]);
        var changes = 0;
        runtime.Changed += (_, _) => changes++;

        var status = await runtime.LoadAsync(Key);

        Assert.Equal(PluginLoadStatus.Failed, status);
        var plugin = Assert.Single(catalog.Installed);
        Assert.Equal(PluginLoadStatus.Failed, plugin.Status);
        Assert.Equal("broken plugin", plugin.Error);
        Assert.False(runtime.IsActive(Key));
        Assert.Equal(0, changes);
    }

    [Fact]
    public async Task LoadAsync_WithoutAnyPluginInTheAssembly_Fails()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        using var runtime = CreateRuntime(catalog, _ => []);

        Assert.Equal(PluginLoadStatus.Failed, await runtime.LoadAsync(Key));
        Assert.Equal("No IPlugin implementation found.", Assert.Single(catalog.Installed).Error);
    }

    [Fact]
    public async Task LoadAsync_ABackgroundServiceThatCantBeCreated_FailsAndLeavesNothingRunning()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        using var runtime = CreateRuntime(catalog, _ => [new TestPlugin("sample",
            (s, _) => s.AddSingleton<IPluginBackgroundService>(_ => throw new InvalidOperationException("no service")))]);

        Assert.Equal(PluginLoadStatus.Failed, await runtime.LoadAsync(Key));
        Assert.Empty(runtime.Active);
        Assert.Equal("no service", Assert.Single(catalog.Installed).Error);
    }

    [Fact]
    public async Task LoadAsync_UnknownOrBeingRemoved_LoadsNothing()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        Assert.Single(catalog.Installed).IsRemovalPending = true;
        using var runtime = CreateRuntime(catalog, _ => [new TestPlugin("sample")]);

        Assert.Equal(PluginLoadStatus.Disabled, await runtime.LoadAsync("ED.Assistant.Plugins.Missing"));
        Assert.Equal(PluginLoadStatus.Disabled, await runtime.LoadAsync(Key));
        Assert.Empty(runtime.Active);
    }

    [Fact]
    public async Task ReloadAsync_ReplacesTheRunningInstance()
    {
        CreateInstalledPlugin(Root);
        var services = new List<TestBackgroundService>();
        using var runtime = CreateRuntime(PluginCatalog.Create(Root), _ => [new TestPlugin("sample", (s, _) =>
        {
            var service = new TestBackgroundService();
            services.Add(service);
            s.AddSingleton<IPluginBackgroundService>(_ => service);
        })]);
        await runtime.LoadAsync(Key);
        var first = Assert.Single(runtime.Active);

        Assert.Equal(PluginLoadStatus.Loaded, await runtime.ReloadAsync(Key));

        var second = Assert.Single(runtime.Active);
        Assert.NotSame(first, second);
        Assert.Equal(2, services.Count);
        Assert.True(services[0].IsDisposed);
        Assert.False(services[1].IsDisposed);
        await services[1].WaitStartedAsync();
    }

    [Fact]
    public async Task GetServices_CollectsFromEveryRunningPlugin_InLoadOrder()
    {
        CreateInstalledPlugin(Root);
        CreateInstalledPlugin(Root, key: Other);
        using var runtime = CreateRuntime(PluginCatalog.Create(Root),
            key => [new TestPlugin(key, (s, _) => s.AddSingleton(new Marker(key)))]);

        await runtime.LoadAsync(Other);
        await runtime.LoadAsync(Key);
        Assert.Equal(new[] { Other, Key }, runtime.GetServices<Marker>().Select(m => m.Key));

        await runtime.UnloadAsync(Other);
        Assert.Equal(new[] { Key }, runtime.GetServices<Marker>().Select(m => m.Key));
    }

    [Fact]
    public async Task ApplyAsync_LoadsTheEnabledPlugins_AndUnloadsTheDisabledOnes()
    {
        CreateInstalledPlugin(Root);
        CreateInstalledPlugin(Root, key: Other);
        var catalog = PluginCatalog.Create(Root);
        using var runtime = CreateRuntime(catalog, key => [new TestPlugin(key)]);
        await runtime.LoadAsync(Key);

        await runtime.ApplyAsync(key => key == Other);

        Assert.Equal(Other, Assert.Single(runtime.Active).Key);
        Assert.Equal(PluginLoadStatus.Disabled, catalog.Installed.Single(p => p.Descriptor.Key == Key).Status);
        Assert.Equal(PluginLoadStatus.Loaded, catalog.Installed.Single(p => p.Descriptor.Key == Other).Status);
    }

    [Fact]
    public async Task ApplyAsync_AFailedPlugin_IsTriedAgainAfterTurningItOffAndOn()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        var broken = true;
        var loads = 0;
        using var runtime = CreateRuntime(catalog, _ =>
        {
            loads++;
            return broken ? Array.Empty<IPlugin>() : new IPlugin[] { new TestPlugin("sample") };
        });
        await runtime.ApplyAsync(_ => true);
        Assert.Equal(PluginLoadStatus.Failed, Assert.Single(catalog.Installed).Status);

        // Saving Settings again doesn't retry a plugin that just failed
        await runtime.ApplyAsync(_ => true);
        Assert.Equal(1, loads);

        broken = false;
        await runtime.ApplyAsync(_ => false);
        Assert.Equal(PluginLoadStatus.Disabled, Assert.Single(catalog.Installed).Status);
        await runtime.ApplyAsync(_ => true);

        Assert.Equal(PluginLoadStatus.Loaded, Assert.Single(catalog.Installed).Status);
        Assert.True(runtime.IsActive(Key));
    }

    [Fact]
    public async Task SavingSettings_AppliesTheToggles()
    {
        CreateInstalledPlugin(Root);
        var catalog = PluginCatalog.Create(Root);
        var storage = new SettingsStorage();
        var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var runtime = CreateRuntime(catalog, _ => [new TestPlugin("sample")], storage: storage);
        runtime.Changed += (_, _) => changed.TrySetResult();

        await storage.SaveAsync(Path.Combine(_folder.FullName, "config.json"), new AppSettings());

        await changed.Task.WaitAsync(WaitLimit);
        Assert.True(runtime.IsActive(Key));
    }

    [Fact]
    public async Task LoadEnabled_LoadsOnlyTheEnabledPlugins_AndStartBackgroundServicesStartsThem()
    {
        CreateInstalledPlugin(Root);
        CreateInstalledPlugin(Root, key: Other);
        var catalog = PluginCatalog.Create(Root);
        var service = new TestBackgroundService();
        using var runtime = CreateRuntime(catalog, key => [new TestPlugin(key,
            (s, _) => s.AddSingleton<IPluginBackgroundService>(_ => service))]);

        runtime.LoadEnabled(key => key == Key);

        Assert.Equal(Key, Assert.Single(runtime.Active).Key);
        Assert.Equal(PluginLoadStatus.Disabled, catalog.Installed.Single(p => p.Descriptor.Key == Other).Status);

        runtime.StartBackgroundServices();
        await service.WaitStartedAsync();
    }

    [Fact]
    public async Task Dispose_StopsAndDisposesEveryPlugin()
    {
        CreateInstalledPlugin(Root);
        var service = new TestBackgroundService();
        var runtime = CreateRuntime(PluginCatalog.Create(Root), _ => [new TestPlugin("sample",
            (s, _) => s.AddSingleton<IPluginBackgroundService>(_ => service))]);
        await runtime.LoadAsync(Key);
        await service.WaitStartedAsync();

        runtime.Dispose();

        Assert.True(service.IsDisposed);
        Assert.Empty(runtime.Active);
        // Nothing loads after shutdown
        Assert.Equal(PluginLoadStatus.Disabled, await runtime.LoadAsync(Key));
    }

    [Fact]
    public async Task PluginsGetADataFolderOfTheirOwn()
    {
        CreateInstalledPlugin(Root);
        string? dataDirectory = null;
        using var runtime = CreateRuntime(PluginCatalog.Create(Root),
            _ => [new TestPlugin("sample", (_, context) => dataDirectory = context.DataDirectory)]);

        await runtime.LoadAsync(Key);

        Assert.Equal(Path.Combine(Root, "_data", "sample"), dataDirectory);
        Assert.True(Directory.Exists(dataDirectory));
    }

    private sealed record Marker(string Key);

    private sealed class NeedsHost(IPluginHost host, ISpeechService speech)
    {
        public IPluginHost Host { get; } = host;
        public ISpeechService Speech { get; } = speech;
    }

    private sealed class DisposableHost : IPluginHost, IDisposable
    {
        public bool IsDisposed { get; private set; }

        public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult(string.Empty);

        public event EventHandler? JournalChanged
        {
            add { }
            remove { }
        }

        public event EventHandler<PluginJournalBatch>? JournalLinesRead
        {
            add { }
            remove { }
        }

        public void Dispose() => IsDisposed = true;
    }
}
