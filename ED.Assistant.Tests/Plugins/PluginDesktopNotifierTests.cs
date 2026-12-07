using ED.Assistant.Application.Notifications;
using ED.Assistant.Plugins;
using Microsoft.Extensions.DependencyInjection;
using static ED.Assistant.Tests.Plugins.PluginTestFiles;

namespace ED.Assistant.Tests.Plugins;

/// <summary>A notifier plugin (Noctalia) takes over while it runs; the platform default comes back when it is unloaded.</summary>
public sealed class PluginDesktopNotifierTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-notifier-");

    private string Root => Path.Combine(_folder.FullName, "plugins");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task Show_UsesTheRunningPluginsNotifier_AndTheDefaultWithoutIt()
    {
        CreateInstalledPlugin(Root);
        var fromPlugin = new RecordingNotifier();
        using var runtime = RuntimeTestPlugins.CreateRuntime(PluginCatalog.Create(Root),
            _ => [new TestPlugin("noctalia", (s, _) => s.AddSingleton<IDesktopNotifier>(fromPlugin))]);
        var fallback = new RecordingNotifier();
        using var notifier = new PluginDesktopNotifier(fallback, runtime);

        notifier.Show("Before", "default");
        await runtime.LoadAsync(Key);
        notifier.Show("While", "plugin");
        await runtime.UnloadAsync(Key);
        notifier.Show("After", "default");

        Assert.Equal(new[] { "Before", "After" }, fallback.Titles);
        Assert.Equal(new[] { "While" }, fromPlugin.Titles);
    }

    [Fact]
    public void Show_WithoutARuntime_UsesTheDefault()
    {
        var fallback = new RecordingNotifier();
        using var notifier = new PluginDesktopNotifier(fallback, null);

        notifier.Show("Title", "message");

        Assert.Same(fallback, notifier.Current);
        Assert.Equal(new[] { "Title" }, fallback.Titles);
    }

    private sealed class RecordingNotifier : IDesktopNotifier
    {
        public List<string> Titles { get; } = [];

        public void Show(string title, string message) => Titles.Add(title);
    }
}
