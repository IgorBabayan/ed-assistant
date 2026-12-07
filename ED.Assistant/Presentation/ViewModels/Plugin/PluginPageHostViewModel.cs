using System.Diagnostics;
using ED.Assistant.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Presentation.ViewModels.Plugin;

public sealed class PluginPageHostViewModel : LoadableViewModel
{
    public PluginPage Page { get; }
    public IPluginPageViewModel Inner { get; }
    public Control View { get; }

    public PluginPageHostViewModel(PluginPage page, IPluginPageViewModel inner,
        IJournalLoaderService loader, IJournalStateStore store, IMemoryCache cache)
        : base(loader, store, cache)
    {
        Page = page;
        Inner = inner;
        View = page.CreateView();
        View.DataContext = inner;
    }

    protected override Task UpdateFromStateAsync(JournalState state, CancellationToken ct)
        => Inner.OnJournalChangedAsync(new PluginJournalSnapshot(
            state.Commander?.Name, state.LoadGame?.ShipFullTitle,
            state.FileName, state.LastEvent?.Event), ct);
}

public interface IPluginRegistry
{
    /// <summary>The pages of the plugins running now. Read on the UI thread: views are created on first read.</summary>
    IReadOnlyList<PluginPageHostViewModel> Pages { get; }

    /// <summary>
    /// A plugin was loaded or unloaded, so <see cref="Pages"/> changed. Raised on the thread that changed the plugins;
    /// the pages of an unloaded plugin are disposed right after it.
    /// </summary>
    event EventHandler? PagesChanged;

    /// <summary>Whether the running plugin <paramref name="pluginKey"/> has settings pages.</summary>
    bool HasSettings(string pluginKey);

    /// <summary>
    /// Fresh settings tabs of the running plugin <paramref name="pluginKey"/>, for one opening of its settings
    /// dialog. Dispose the session when the dialog closes. Never throws: a broken page is skipped.
    /// </summary>
    PluginSettingsSession CreateSettingsSession(string pluginKey);
}

/// <summary>
/// Plugin pages and settings pages of the running plugins (<see cref="IPluginRuntime"/>). A plugin's page view
/// models are created once per load, so a page keeps its state while other plugins come and go.
/// </summary>
internal sealed class PluginRegistry : IPluginRegistry, IDisposable
{
    private sealed record SettingsEntry(IPlugin Plugin, IReadOnlyList<PluginSettingsPage> Pages);

    private readonly IPluginRuntime _runtime;
    private readonly IServiceProvider _sp;
    private readonly Lock _lock = new();
    private readonly Dictionary<ActivePlugin, IReadOnlyList<PluginPageHostViewModel>> _pages = new();
    private readonly Dictionary<ActivePlugin, IReadOnlyList<SettingsEntry>> _settings = new();
    private IReadOnlyList<PluginPageHostViewModel>? _all;

    public event EventHandler? PagesChanged;

    public PluginRegistry(IPluginRuntime runtime, IServiceProvider sp)
    {
        _runtime = runtime;
        _sp = sp;
        _runtime.Changed += OnRuntimeChanged;
    }

    public IReadOnlyList<PluginPageHostViewModel> Pages
    {
        get
        {
            lock (_lock)
            {
                if (_all is not null)
                    return _all;

                var all = new List<PluginPageHostViewModel>();
                foreach (var active in _runtime.Active)
                {
                    if (!_pages.TryGetValue(active, out var pages))
                        _pages[active] = pages = CreatePages(active);

                    all.AddRange(pages);
                }

                return _all = all;
            }
        }
    }

    public bool HasSettings(string pluginKey)
        => Find(pluginKey) is { } active && GetSettings(active).Count > 0;

    public PluginSettingsSession CreateSettingsSession(string pluginKey)
    {
        if (Find(pluginKey) is not { } active || GetSettings(active) is not { Count: > 0 } entries)
            return PluginSettingsSession.Empty;

        IServiceScope scope;
        try
        {
            // Own scope: transient settings view models are disposed with it, not kept by the plugin's container
            scope = active.Services.CreateScope();
        }
        catch (ObjectDisposedException)
        {
            // Unloaded meanwhile
            return PluginSettingsSession.Empty;
        }

        var tabs = new List<PluginSettingsTabViewModel>();
        foreach (var (plugin, pages) in entries)
        {
            foreach (var page in pages)
            {
                try
                {
                    var inner = (IPluginSettingsViewModel)scope.ServiceProvider.GetRequiredService(page.ViewModelType);
                    var view = page.CreateView();
                    view.DataContext = inner;
                    tabs.Add(new PluginSettingsTabViewModel(plugin.Name, page, inner, view));
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"{plugin.Id}: settings page '{page.Title}' failed to create: {ex}");
                }
            }
        }

        return new PluginSettingsSession(scope, tabs);
    }

    public void Dispose()
    {
        _runtime.Changed -= OnRuntimeChanged;

        List<PluginPageHostViewModel> pages;
        lock (_lock)
        {
            pages = [.. _pages.Values.SelectMany(p => p)];
            _pages.Clear();
            _settings.Clear();
            _all = null;
        }

        DisposeAll(pages);
    }

    private void OnRuntimeChanged(object? sender, EventArgs e)
    {
        var removed = new List<PluginPageHostViewModel>();
        lock (_lock)
        {
            var active = _runtime.Active.ToHashSet();
            foreach (var plugin in _pages.Keys.Where(p => !active.Contains(p)).ToList())
            {
                removed.AddRange(_pages[plugin]);
                _pages.Remove(plugin);
            }

            foreach (var plugin in _settings.Keys.Where(p => !active.Contains(p)).ToList())
                _settings.Remove(plugin);

            _all = null;
        }

        // Listeners leave an unloaded plugin's page first, then it is disposed
        PagesChanged?.Invoke(this, EventArgs.Empty);
        DisposeAll(removed);
    }

    private List<PluginPageHostViewModel> CreatePages(ActivePlugin active)
    {
        var result = new List<PluginPageHostViewModel>();
        foreach (var plugin in active.Plugins)
        {
            foreach (var page in SafeGet(plugin, p => p.GetPages()))
            {
                try
                {
                    var inner = (IPluginPageViewModel)active.Services.GetRequiredService(page.ViewModelType);
                    result.Add(ActivatorUtilities.CreateInstance<PluginPageHostViewModel>(_sp, page, inner));
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"{plugin.Id}: page '{page.Title}' failed to create: {ex}");
                }
            }
        }

        return result;
    }

    private IReadOnlyList<SettingsEntry> GetSettings(ActivePlugin active)
    {
        lock (_lock)
        {
            if (!_settings.TryGetValue(active, out var entries))
            {
                _settings[active] = entries = active.Plugins
                    .Select(p => new SettingsEntry(p, SafeGet(p, plugin => plugin.GetSettingsPages())))
                    .Where(e => e.Pages.Count > 0)
                    .ToList();
            }

            return entries;
        }
    }

    private ActivePlugin? Find(string key) => _runtime.Active
        .FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

    private static void DisposeAll(IEnumerable<PluginPageHostViewModel> pages)
    {
        foreach (var page in pages)
        {
            try
            {
                page.Dispose();
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Disposing plugin page '{page.Page.Title}' failed: {ex}");
            }
        }
    }

    private static IReadOnlyList<T> SafeGet<T>(IPlugin plugin, Func<IPlugin, IEnumerable<T>> get)
    {
        try { return get(plugin).ToList(); }
        catch (Exception ex) { Trace.WriteLine($"{plugin.Id}: {ex}"); return []; }
    }
}
