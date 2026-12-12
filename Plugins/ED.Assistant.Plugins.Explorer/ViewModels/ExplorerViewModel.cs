using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Services;
using ED.Assistant.Plugins.Explorer.Valuation;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Plugins.Explorer.ViewModels;

public sealed partial class ExplorerViewModel : ObservableObject, IPluginPageViewModel, IDisposable
{
    /// <summary>Rows per page: filtering, sorting and paging run in SQL, one page is loaded at a time.</summary>
    public const int PageSize = 25;

    /// <summary>The page opens on the worlds explorers look for, the latest scans first.</summary>
    public const string DefaultCategory = ExplorerCategories.EarthlikeWater;

    public const string DefaultSort = ExplorerQuery.SortNewest;

    // Pager buttons around the current page
    private const int PagerWindow = 2;

    // Typing in the search box: query once the user pauses
    private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(250);

    private readonly ExplorerDbFactory _dbFactory;
    private readonly ExplorerSyncService _sync;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private CancellationTokenSource? _search;

    public ObservableCollection<ExplorerItemViewModel> Items { get; } = [];

    public ObservableCollection<ExplorerPageButton> Pages { get; } = [];

    public IReadOnlyList<ExplorerCategoryViewModel> Categories { get; }

    public IReadOnlyList<ExplorerScanFilterViewModel> ScanFilters { get; }

    public IReadOnlyList<string> CategoryKeys => ExplorerCategories.Keys;

    public IReadOnlyList<string> SortOptions => ExplorerQuery.Sorts;

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SelectedCategory { get; set; } = DefaultCategory;

    [ObservableProperty]
    public partial string SelectedSort { get; set; } = DefaultSort;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviousPage), nameof(HasNextPage))]
    public partial int CurrentPage { get; set; } = 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviousPage), nameof(HasNextPage))]
    public partial int PageCount { get; private set; } = 1;

    [ObservableProperty]
    public partial string RangeText { get; private set; } = "0 of 0";

    // Summary tiles (every unsold body, before the filters)
    [ObservableProperty]
    public partial int UnsoldCount { get; set; }

    [ObservableProperty]
    public partial string UnsoldValue { get; set; } = "—";

    [ObservableProperty]
    public partial int FirstDiscoveryCount { get; set; }

    [ObservableProperty]
    public partial string TopValue { get; private set; } = "—";

    [ObservableProperty]
    public partial string TopType { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImportMessage))]
    public partial string? ImportMessage { get; set; }

    [ObservableProperty]
    public partial bool IsImportError { get; set; }

    [ObservableProperty]
    public partial bool IsImporting { get; set; }

    [ObservableProperty]
    public partial int ImportProgress { get; set; }

    [ObservableProperty]
    public partial int ImportTotal { get; set; } = 1;

    public bool HasImportMessage => ImportMessage is not null;

    public bool HasItems => Items.Count > 0;

    public bool HasPreviousPage => CurrentPage > 1;

    public bool HasNextPage => CurrentPage < PageCount;

    public ExplorerViewModel(ExplorerDbFactory dbFactory, ExplorerSyncService sync)
    {
        _dbFactory = dbFactory;
        _sync = sync;

        Categories = [.. ExplorerCategories.Keys.Select(key => new ExplorerCategoryViewModel(key, ExplorerCategories.Icon(key)))];
        ScanFilters = [.. ExplorerQuery.AllScanKinds.Select(kind => new ExplorerScanFilterViewModel(kind, OnFiltersChanged))];
        UpdateCategorySelection();

        _sync.Progress += OnProgress;
        _sync.Synced += OnSynced;

        _ = RefreshWhenReadyAsync();
    }

    public void Dispose()
    {
        _sync.Progress -= OnProgress;
        _sync.Synced -= OnSynced;
        _search?.Cancel();
        _search?.Dispose();
        _refreshGate.Dispose();
    }

    // The data lives in the DB; a journal change is only a hint to re-read it
    public Task OnJournalChangedAsync(PluginJournalSnapshot snapshot, CancellationToken ct) =>
        _sync.Ready.IsCompletedSuccessfully ? RefreshAsync(ct) : Task.CompletedTask;

    [RelayCommand]
    private void DismissImportMessage() => ImportMessage = null;

    [RelayCommand]
    private void SelectCategory(string? category) =>
        SelectedCategory = category is not null && ExplorerCategories.Keys.Contains(category) ? category : ExplorerCategories.All;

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

    partial void OnSelectedCategoryChanged(string value)
    {
        UpdateCategorySelection();
        OnFiltersChanged();
    }

    partial void OnSelectedSortChanged(string value) => OnFiltersChanged();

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

    // Another filter: back to the first page
    private void OnFiltersChanged()
    {
        CurrentPage = 1;
        _ = RefreshSafeAsync();
    }

    private void UpdateCategorySelection()
    {
        foreach (var category in Categories)
            category.IsSelected = category.Key == SelectedCategory;
    }

    private ExplorerFilter CurrentFilter() => new(
        SearchText,
        SelectedCategory ?? ExplorerCategories.All,
        ScanFilters.Where(f => f.IsChecked).Select(f => f.Kind).ToHashSet(),
        SelectedSort ?? DefaultSort);

    private async Task RefreshWhenReadyAsync()
    {
        try
        {
            await _sync.Ready;
            await RefreshAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // A setup failure is reported through Synced
            Trace.WriteLine($"Explorer initial refresh failed: {ex.Message}");
        }
    }

    private void OnProgress(object? sender, ExplorerSyncProgress progress) =>
        Dispatcher.UIThread.Post(() =>
        {
            IsImporting = true;
            IsImportError = false;
            ImportTotal = Math.Max(1, progress.FilesTotal);
            ImportProgress = progress.FilesRead;
            ImportMessage = $"Reading journals for exploration data… {progress.FilesRead}/{progress.FilesTotal}";
        });

    private void OnSynced(object? sender, ExplorerSyncResult result)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!result.IsSuccess)
            {
                IsImporting = false;
                IsImportError = true;
                ImportMessage = $"Journal scan failed: {result.Error}";
                return;
            }

            if (!result.IsInitialImport)
                return;

            IsImporting = false;
            IsImportError = false;
            ImportMessage = result.BodiesAdded > 0
                ? $"Imported {result.BodiesAdded} scanned bodies from {result.FilesRead} journals in {result.Folder}"
                : $"No exploration data found in {result.Folder}";
        });

        if (result.HasChanges)
            _ = RefreshSafeAsync();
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
            Trace.WriteLine($"Explorer refresh failed: {ex}");
        }
    }

    private sealed record BodyGroup(string PlanetClass, bool IsMapped, bool WasDiscovered, bool WasMapped, bool IsValuable,
        int Count, long Value);

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        await _refreshGate.WaitAsync(cancellationToken);
        try
        {
            // Read on the UI thread before going off it
            var (filter, page) = await Dispatcher.UIThread.InvokeAsync(() => (CurrentFilter(), CurrentPage));

            // Microsoft.Data.Sqlite executes "async" queries synchronously: keep the DB work off the UI thread
            var result = await Task.Run(async () =>
            {
                await using var db = _dbFactory.Create();
                var active = db.Bodies.AsNoTracking().Where(x => x.IsActive);

                // Tiles and filter counts from one grouped query: a handful of rows whatever the trip
                var groups = await active
                    .GroupBy(x => new { x.PlanetClass, x.IsMapped, x.WasDiscovered, x.WasMapped, x.IsValuable })
                    .Select(g => new BodyGroup(g.Key.PlanetClass, g.Key.IsMapped, g.Key.WasDiscovered, g.Key.WasMapped,
                        g.Key.IsValuable, g.Count(), g.Sum(x => x.Value)))
                    .ToListAsync(cancellationToken);

                var top = await active.OrderByDescending(x => x.Value).ThenBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);

                var filtered = ExplorerQuery.Filter(active, filter);
                var count = await filtered.CountAsync(cancellationToken);
                var pages = Math.Max(1, (count + PageSize - 1) / PageSize);
                var current = Math.Clamp(page, 1, pages);

                var rows = await ExplorerQuery.Sort(filtered, filter.Sort)
                    .Skip((current - 1) * PageSize)
                    .Take(PageSize)
                    .ToListAsync(cancellationToken);

                // One primary-key lookup: which rows are this session's finds
                var sessionStart = ExplorerMeta.ParseDate(await db.Meta.AsNoTracking()
                    .Where(m => m.Key == ExplorerMeta.SessionStart)
                    .Select(m => m.Value)
                    .FirstOrDefaultAsync(cancellationToken));

                return (groups, top, count, pages, current, rows, sessionStart);
            }, cancellationToken);

            var offset = (result.current - 1) * PageSize;
            var items = result.rows
                .Select((row, i) => ExplorerItemViewModel.From(row, offset + i + 1, result.top is { } top && row.Id == top.Id, result.sessionStart))
                .ToArray();

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                Items.Clear();
                foreach (var item in items)
                    Items.Add(item);

                var groups = result.groups;
                UnsoldCount = groups.Sum(g => g.Count);
                var total = groups.Sum(g => g.Value);
                UnsoldValue = total > 0 ? Formatting.Compact(total) : "—";
                FirstDiscoveryCount = groups.Where(g => !g.WasDiscovered).Sum(g => g.Count);
                TopValue = result.top is { Value: > 0 } top ? Formatting.Credits(top.Value) : "—";
                TopType = result.top is { } best ? BodyValueCatalog.DisplayName(best) : string.Empty;

                foreach (var category in Categories)
                    category.Count = groups.Where(g => ExplorerCategories.Contains(category.Key, g.PlanetClass, g.IsValuable)).Sum(g => g.Count);

                foreach (var scan in ScanFilters)
                    scan.Count = groups.Where(g => KindOf(g) == scan.Kind).Sum(g => g.Count);

                CurrentPage = result.current;
                PageCount = result.pages;
                RangeText = result.count == 0
                    ? "0 of 0"
                    : $"{offset + 1:N0} – {offset + items.Length:N0} of {result.count:N0}";
                UpdatePager();

                OnPropertyChanged(nameof(HasItems));
            });
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private static ScanKind KindOf(BodyGroup g) => BodyValueCatalog.GetScanKind(new ExplorerBody
    {
        IsMapped = g.IsMapped,
        WasDiscovered = g.WasDiscovered,
        WasMapped = g.WasMapped
    });

    private void UpdatePager()
    {
        Pages.Clear();
        foreach (var number in PagerNumbers(CurrentPage, PageCount, PagerWindow))
            Pages.Add(new ExplorerPageButton(number, number == CurrentPage));
    }

    /// <summary>Page numbers around the current one: 1 2 [3] 4 5 for page 3 with a window of 2.</summary>
    public static IReadOnlyList<int> PagerNumbers(int current, int count, int window)
    {
        if (count <= 1)
            return [1];

        var first = Math.Max(1, current - window);
        var last = Math.Min(count, current + window);
        return [.. Enumerable.Range(first, last - first + 1)];
    }
}
