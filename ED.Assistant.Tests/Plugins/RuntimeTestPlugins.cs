using ED.Assistant.Application.Settings;
using ED.Assistant.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Tests.Plugins;

/// <summary>In-memory plugins for <see cref="PluginRuntime"/>: no assembly is loaded, no folder is copied.</summary>
internal static class RuntimeTestPlugins
{
    public static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(5);

    /// <param name="plugins">The plugins of an installed folder, by key; called on every load.</param>
    public static PluginRuntime CreateRuntime(PluginCatalog catalog, Func<string, IReadOnlyList<IPlugin>> plugins,
        IPluginHost? host = null, ISettingsStorage? storage = null)
        => new(catalog, host ?? new FakePluginHost(), Path.Combine(catalog.Root, "test.db"), storage: storage,
            load: descriptor => new PluginBuild(descriptor.Directory, plugins(descriptor.Key)));
}

internal sealed class TestPlugin(string id, Action<IServiceCollection, IPluginContext>? configure = null) : IPlugin
{
    public string Id { get; } = id;
    public string Name => "Test " + Id;
    public Version Version { get; } = new(1, 0);

    public List<PluginSettingsPage> SettingsPages { get; } = [];

    public void ConfigureServices(IServiceCollection services, IPluginContext context) => configure?.Invoke(services, context);

    public IEnumerable<PluginPage> GetPages() => [];

    public IEnumerable<PluginSettingsPage> GetSettingsPages() => SettingsPages;
}

/// <summary>Runs until it is cancelled, like a plugin following the journal.</summary>
internal sealed class TestBackgroundService : IPluginBackgroundService, IDisposable
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool WasCancelled { get; private set; }
    public bool IsDisposed { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _started.TrySetResult();
        try
        {
            await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            WasCancelled = true;
            throw;
        }
    }

    public Task WaitStartedAsync() => _started.Task.WaitAsync(RuntimeTestPlugins.WaitLimit);

    public void Dispose() => IsDisposed = true;
}

internal sealed class FakePluginHost : IPluginHost
{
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
}
