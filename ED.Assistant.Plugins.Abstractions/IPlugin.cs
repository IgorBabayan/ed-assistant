using Avalonia.Controls;
using Material.Icons;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins;

public interface IPlugin
{
    string Id { get; }
    string Name { get; }
    Version Version { get; }

    /// <summary>
    /// Registers the plugin's services into a container of its own, created each time the plugin is loaded (at
    /// startup, or when it is installed, updated or enabled while the app runs) and disposed when it is unloaded:
    /// implement <see cref="IDisposable"/> to unsubscribe from host events. From the host it holds
    /// <see cref="IPluginHost"/> and <see cref="ISpeechService"/>.
    /// </summary>
    void ConfigureServices(IServiceCollection services, IPluginContext context);

    IEnumerable<PluginPage> GetPages();

    /// <summary>
    /// Tabs this plugin adds to the Settings window. Default: none.
    /// A default member, so plugins built against an older Abstractions still load.
    /// </summary>
    IEnumerable<PluginSettingsPage> GetSettingsPages() => [];
}

public sealed record PluginPage(
    string Title,
    MaterialIconKind Icon,
    Type ViewModelType,          // must implement IPluginPageViewModel, registered in ConfigureServices
    Func<Control> CreateView)
{
    /// <summary>
    /// The sidebar group the page is listed in: one of <see cref="PluginPageGroups"/>. Null or unknown: the
    /// host picks one (known pages) or lists it under "Plugins". An init-only property rather than a constructor
    /// parameter, so plugins built against an older Abstractions still load.
    /// </summary>
    public string? Group { get; init; }
}

/// <summary>Sidebar groups a <see cref="PluginPage"/> can ask for with <see cref="PluginPage.Group"/>.</summary>
public static class PluginPageGroups
{
    public const string Exploration = "exploration";
    public const string ShipAndEquipment = "ship";
    public const string Activities = "activities";
    public const string Utilities = "utilities";
    public const string Plugins = "plugins";
}

public interface IPluginPageViewModel
{
    /// <summary>Called on a background thread. Marshal UI changes to Dispatcher.UIThread.</summary>
    Task OnJournalChangedAsync(PluginJournalSnapshot snapshot, CancellationToken ct);
    void OnNavigatedTo() { }
    void OnNavigatedFrom() { }
}

public interface IPluginContext
{
    string PluginDirectory { get; }
    string DataDirectory { get; }   // writable, per-plugin

    /// <summary>
    /// The host's SQLite database. Plugins may add their own tables to it, but must keep
    /// their own migrations history table so they never touch the host's migrations.
    /// </summary>
    string DatabasePath { get; }

    /// <summary>
    /// Settings of type <typeparamref name="T"/>, stored as JSON in <see cref="DataDirectory"/>
    /// (so they are deleted together with the addon's data). Returns the same instance for the same type.
    /// The host does not register it: call <c>services.AddSingleton(context.GetSettings&lt;MySettings&gt;())</c>.
    /// </summary>
    IPluginSettings<T> GetSettings<T>() where T : class, new();
}

public sealed record PluginJournalSnapshot(
    string? Commander, string? Ship, string? FileName, string? LastEventName);
