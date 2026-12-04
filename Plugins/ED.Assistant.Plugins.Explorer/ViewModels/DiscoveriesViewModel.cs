using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Services;
using Material.Icons;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Plugins.Explorer.ViewModels;

/// <summary>A kind button of the filter column: "First mapped 42".</summary>
public sealed partial class DiscoveryKindViewModel(DiscoveryKind? kind) : ObservableObject
{
    public DiscoveryKind? Kind { get; } = kind;
    public string Title { get; } = DiscoveryQuery.Title(kind);
    public MaterialIconKind Icon { get; } = DiscoveryQuery.Icon(kind);

    [ObservableProperty]
    public partial int Count { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>
/// The discovery log: what the commander was first to discover, map or walk on, and new codex
/// entries. Filters and pages run in SQL; only a page of rows is loaded.
/// </summary>
public sealed partial class DiscoveriesViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    public const int PageSize = 25;

    private const int PagerWindow = 2;
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(250);

    private readonly ExplorerDbFactory _dbFactory;
    private readonly ExplorerSyncService _sync;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private CancellationTokenSource? _search;

    public ObservableCollection<DiscoveryItemViewModel> Items { get; } = [];

    public ObservableCollection<ExplorerPageButton> Pages { get; } = [];

    public IReadOnlyList<DiscoveryKindViewModel> Kinds { get; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial DiscoveryKind? SelectedKind { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviousPage), nameof(HasNextPage))]
    public partial int CurrentPage { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviousPage), nameof(HasNextPage))]
    public partial int PageCount { get; private set; } = 1;

    [ObservableProperty]
    public partial string RangeText { get; private set; } = "0 of 0";

    // Summary tiles (the whole log, before the filters)
    [ObservableProperty]
    public partial int FirstDiscoveredCount { get; private set; }

    [ObservableProperty]
    public partial int FirstMappedCount { get; private set; }

    [ObservableProperty]
    public partial int FirstFootfallCount { get; private set; }

    [ObservableProperty]
    public partial int CodexCount { get; private set; }

    [ObservableProperty]
    public partial string CodexValue { get; private set; } = string.Empty;

    public bool HasItems => Items.Count > 0;
    public bool HasPreviousPage => CurrentPage > 1;
    public bool HasNextPage => CurrentPage < PageCount;

    public DiscoveriesViewModel(ExplorerDbFactory dbFactory, ExplorerSyncService sync)
    {
        _dbFactory = dbFactory;
        _sync = sync;

        Kinds = [new DiscoveryKindViewModel(null), .. DiscoveryQuery.Kinds.Select(k => new DiscoveryKindViewModel(k))];
        UpdateKindSelection();

        _sync.Synced += OnSynced;
        _ = RefreshWhenReadyAsync();
    }

    public void Dispose()
    {
        _sync.Synced -= OnSynced;
        _search?.Cancel();
        _search?.Dispose();
        _refreshGate.Dispose();
    }

    // The log lives in the DB and changes only through the sync service (Synced)
    public Task OnJournalChangedAsync(PluginJournalSnapshot snapshot, CancellationToken ct) => Task.CompletedTask;

    [RelayCommand]
    private void SelectKind(DiscoveryKind? kind) => SelectedKind = kind;

    [RelayCommand]
    private void GoToPage(int page)
    {
        var target = Math.Clamp(page, 1, PageCount);
        if (target == CurrentPage)
            return;

        CurrentPage = target;
        _ = RefreshSafeAsync();
    }

    [RelayCommand]
    private void PreviousPage() => GoToPage(CurrentPage - 1);

    [RelayCommand]
    private void NextPage() => GoToPage(CurrentPage + 1);

    partial void OnSelectedKindChanged(DiscoveryKind? value)
    {
        UpdateKindSelection();
        OnFiltersChanged();
    }

    partial void OnSearchTextChanged(string value)
    {
        _search?.Cancel();
        _search?.Dispose();
        _search = new CancellationTokenSource();
        _ = SearchAfterPauseAsync(_search.Token);
    }

    private async Task SearchAfterPauseAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SearchDelay, cancellationToken);
            await Dispatcher.UIThread.InvokeAsync(OnFiltersChanged);
        }
        catch (OperationCanceledException)
        {
            // A newer key press
        }
    }

    private void OnFiltersChanged()
    {
        CurrentPage = 1;
        _ = RefreshSafeAsync();
    }

    private void UpdateKindSelection()
    {
        foreach (var kind in Kinds)
            kind.IsSelected = kind.Kind == SelectedKind;
    }

    private void OnSynced(object? sender, ExplorerSyncResult result)
    {
        if (result.DiscoveriesAdded > 0)
            _ = RefreshSafeAsync();
    }

    private async Task RefreshWhenReadyAsync()
    {
        try
        {
            await _sync.Ready;
            await RefreshAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // A setup failure is reported on the Explorer page
            Trace.WriteLine($"Discoveries initial refresh failed: {ex.Message}");
        }
    }

    private async Task RefreshSafeAsync()
    {
        try
        {
            if (_sync.Ready.IsCompletedSuccessfully)
                await RefreshAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"Discoveries refresh failed: {ex}");
        }
    }

    private sealed record KindTotal(DiscoveryKind Kind, int Count, long Value);

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            var (kind, search, page) = await Dispatcher.UIThread.InvokeAsync(() => (SelectedKind, SearchText, CurrentPage));

            // Microsoft.Data.Sqlite runs "async" queries synchronously: keep the DB work off the UI thread
            var result = await Task.Run(async () =>
            {
                await using var db = _dbFactory.Create();
                var all = db.Discoveries.AsNoTracking();

                // Tiles and kind counts: one grouped query, four rows at most
                var totals = await all
                    .GroupBy(x => x.Kind)
                    .Select(g => new KindTotal(g.Key, g.Count(), g.Sum(x => x.Value)))
                    .ToListAsync(cancellationToken);

                var filtered = DiscoveryQuery.Filter(all, kind, search);
                var count = await filtered.CountAsync(cancellationToken);
                var pages = Math.Max(1, (count + PageSize - 1) / PageSize);
                var current = Math.Clamp(page, 1, pages);

                var rows = await DiscoveryQuery.Newest(filtered)
                    .Skip((current - 1) * PageSize)
                    .Take(PageSize)
                    .ToListAsync(cancellationToken);

                return (totals, count, pages, current, rows);
            }, cancellationToken);

            var items = result.rows.Select(DiscoveryItemViewModel.From).ToArray();
            var offset = (result.current - 1) * PageSize;

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Items.Clear();
                foreach (var item in items)
                    Items.Add(item);

                int CountOf(DiscoveryKind k) => result.totals.Where(t => t.Kind == k).Sum(t => t.Count);
                FirstDiscoveredCount = CountOf(DiscoveryKind.FirstDiscovery);
                FirstMappedCount = CountOf(DiscoveryKind.FirstMapped);
                FirstFootfallCount = CountOf(DiscoveryKind.FirstFootfall);
                CodexCount = CountOf(DiscoveryKind.Codex);
                var vouchers = result.totals.Where(t => t.Kind == DiscoveryKind.Codex).Sum(t => t.Value);
                CodexValue = vouchers > 0 ? Formatting.Compact(vouchers) + " cr in vouchers" : string.Empty;

                foreach (var k in Kinds)
                    k.Count = k.Kind is { } only ? CountOf(only) : result.totals.Sum(t => t.Count);

                CurrentPage = result.current;
                PageCount = result.pages;
                RangeText = result.count == 0
                    ? "0 of 0"
                    : $"{offset + 1:N0} – {offset + items.Length:N0} of {result.count:N0}";

                Pages.Clear();
                foreach (var number in ExplorerViewModel.PagerNumbers(CurrentPage, PageCount, PagerWindow))
                    Pages.Add(new ExplorerPageButton(number, number == CurrentPage));

                OnPropertyChanged(nameof(HasItems));
            });
        }
        finally
        {
            _refreshGate.Release();
        }
    }
}
