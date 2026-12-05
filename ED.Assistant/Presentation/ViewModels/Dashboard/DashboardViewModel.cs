using System.Diagnostics;
using System.Globalization;
using ED.Assistant.Application.Dialog;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Galnet;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Route;
using ED.Assistant.Domain.DTO;
using ED.Assistant.Domain.Enums;
using ED.Assistant.Extensions;
using ED.Assistant.Presentation.Collections;
using ED.Assistant.Presentation.Helpers.Dashboard;
using ED.Assistant.Presentation.ViewModels.Shell;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Presentation.ViewModels.Dashboard;

public partial class DashboardViewModel : LoadableViewModel
{
	private const int RecentEventsDisplayLimit = 8;

	// "2 min ago" texts go stale: rebuild once a minute (only the visible dashboard does the work)
	private static readonly TimeSpan RelativeTimeRefresh = TimeSpan.FromMinutes(1);
	private readonly ThreadingTimer _relativeTimeTimer;

	// Enum ranges never change: compute once instead of on every update
	private static readonly ushort MaxCombat = GetMaxRank<CombatRankEnum>();
	private static readonly ushort MaxTrade = GetMaxRank<TradeRankEnum>();
	private static readonly ushort MaxExplore = GetMaxRank<ExploreRankEnum>();
	private static readonly ushort MaxSoldier = GetMaxRank<SoldierRankEnum>();
	private static readonly ushort MaxExobiologist = GetMaxRank<ExobiologistRankEnum>();
	private static readonly ushort MaxCqc = GetMaxRank<CQCRankEnum>();
	private static readonly ushort MaxEmpire = GetMaxRank<EmpireRankEnum>();
	private static readonly ushort MaxFederation = GetMaxRank<FederationRankEnum>();

	private readonly ISampleDistanceTracker? _sampleTracker;
	private readonly IRouteTracker? _routeTracker;
	private readonly IUnsoldDataService? _unsold;
	private int _unsoldRequested;
	private readonly IGalnetNews? _galnet;
	private readonly IUrlLauncher? _urls;

	// Galnet articles shown (UI thread); replaced as a whole when new ones arrive
	private IReadOnlyList<GalnetArticle> _news = [];
	private volatile IReadOnlyList<GalnetArticle>? _newsShown;
	private int _newsIndex;

	// Last RankEvent turned into rows; the event object is replaced only when a new Rank line arrives
	private RankEvent? _lastRanks;

	[ObservableProperty]
	public partial DashboardSummary Summary { get; private set; } = DashboardSummary.Empty;

	/// <summary>The commander's best rank, e.g. "Elite"; all ranks are in <see cref="Ranks"/>.</summary>
	[ObservableProperty]
	public partial string TopRank { get; private set; } = DashboardSummary.Missing;

	[ObservableProperty]
	public partial ObservableCollection<RankDTO>? Ranks { get; set; } = [];

	/// <summary>Journal folder and auto watch state, shared with the shell.</summary>
	public JournalSessionViewModel Session { get; }

	/// <summary>The Galnet article shown; null until there is news.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasNews))]
	public partial GalnetArticle? News { get; private set; }

	/// <summary>"1 / 10".</summary>
	[ObservableProperty]
	public partial string NewsPosition { get; private set; } = string.Empty;

	public bool HasNews => News is not null;

	/// <summary>Distance to the earlier samples of the species being sampled; hidden when none.</summary>
	[ObservableProperty]
	public partial SampleDistanceDisplay SampleDistance { get; private set; } = SampleDistanceDisplay.Hidden;

	/// <summary>The plotted route: next systems, jumps left and whether the fuel lasts; hidden when none.</summary>
	[ObservableProperty]
	public partial RouteDisplay Route { get; private set; } = RouteDisplay.Hidden;

	/// <summary>Since the last login: time, travel, scans, earnings per hour and the unsold data at risk.</summary>
	[ObservableProperty]
	public partial SessionDisplay ThisSession { get; private set; } = SessionDisplay.Hidden;

	public BulkObservableCollection<DashboardSignalViewModel> Signals { get; } = [];

	public BulkObservableCollection<RecentEventViewModel> RecentEvents { get; } = [];

	public bool HasSignals => Signals.Count > 0;

	public bool HasRecentEvents => RecentEvents.Count > 0;

	public int SignalCount => Signals.Count;

	public DashboardViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache, JournalSessionViewModel session, ISampleDistanceTracker? sampleTracker = null,
		IRouteTracker? routeTracker = null, IUnsoldDataService? unsold = null, IGalnetNews? galnet = null,
		IUrlLauncher? urls = null)
		: base(journalLoader, stateStore, memoryCache)
	{
		_urls = urls;
		_galnet = galnet;
		if (_galnet is not null)
			_galnet.Changed += OnNewsChanged;

		Session = session;
		_relativeTimeTimer = new ThreadingTimer(_ => Invalidate(), null, RelativeTimeRefresh, RelativeTimeRefresh);

		_sampleTracker = sampleTracker;
		if (_sampleTracker is not null)
		{
			SampleDistance = SampleDistanceDisplay.From(_sampleTracker.Current);
			_sampleTracker.ProgressChanged += OnSampleProgressChanged;
		}

		_routeTracker = routeTracker;
		if (_routeTracker is not null)
		{
			Route = RouteDisplay.From(_routeTracker.Current);
			_routeTracker.ProgressChanged += OnRouteProgressChanged;
		}

		_unsold = unsold;
		if (_unsold is not null)
			_unsold.Changed += OnUnsoldChanged;
	}

	// The evaluator table changed: the session strip shows the new carried value
	private void OnUnsoldChanged(object? sender, EventArgs e) => Invalidate();

	// New Galnet articles: shown from the newest
	private void OnNewsChanged(object? sender, EventArgs e)
	{
		if (_galnet is null)
			return;
		var articles = _galnet.Articles;
		RunOnUIThread(() => ShowNews(articles, keepPlace: false));
	}

	/// <summary>Shows the articles. UI thread only; tests call it directly.</summary>
	internal void ShowNews(IReadOnlyList<GalnetArticle> articles, bool keepPlace)
	{
		_news = articles;
		_newsShown = articles;
		if (!keepPlace || _newsIndex >= articles.Count)
			_newsIndex = 0;
		ShowNewsAt(_newsIndex);
	}

	private void ShowNewsAt(int index)
	{
		_newsIndex = _news.Count == 0 ? 0 : (index % _news.Count + _news.Count) % _news.Count;
		News = _news.Count == 0 ? null : _news[_newsIndex];
		NewsPosition = _news.Count == 0
			? string.Empty
			: $"{(_newsIndex + 1).ToString(CultureInfo.InvariantCulture)} / {_news.Count.ToString(CultureInfo.InvariantCulture)}";
		OpenNewsCommand.NotifyCanExecuteChanged();
	}

	[RelayCommand]
	private void NextNews() => ShowNewsAt(_newsIndex + 1);

	[RelayCommand]
	private void PreviousNews() => ShowNewsAt(_newsIndex - 1);

	private bool CanOpenNews() => News?.Url is not null && _urls is not null;

	[RelayCommand(CanExecute = nameof(CanOpenNews))]
	private void OpenNews()
	{
		if (News?.Url is { } url)
			_urls?.Open(url);
	}

	// Published only on a jump, a new route or a change in the jumps the fuel lasts
	private void OnRouteProgressChanged(object? sender, RouteProgress? progress)
	{
		var display = RouteDisplay.From(progress);
		RunOnUIThread(() => Route = display);
	}

	// The tracker publishes only whole-metre or clear-state changes: cheap enough to show at once,
	// independent of the journal state updates
	private void OnSampleProgressChanged(object? sender, SampleProgress? progress)
	{
		var display = SampleDistanceDisplay.From(progress);
		RunOnUIThread(() => SampleDistance = display);
	}

	protected override void OnDispose()
	{
		if (_sampleTracker is not null)
			_sampleTracker.ProgressChanged -= OnSampleProgressChanged;
		if (_routeTracker is not null)
			_routeTracker.ProgressChanged -= OnRouteProgressChanged;
		if (_unsold is not null)
			_unsold.Changed -= OnUnsoldChanged;
		if (_galnet is not null)
			_galnet.Changed -= OnNewsChanged;
		_relativeTimeTimer.Dispose();
		base.OnDispose();
	}

	protected override void UpdateFromState(JournalState state)
	{
		// Build display rows here: the journal watcher calls this right after applying
		// new lines, so the state is consistent now and may change later.
		var signals = DashboardSignalsBuilder.Build(state, DateTime.UtcNow).ToList();
		var recentEvents = RecentEventsBuilder.Build(state.RecentEvents, RecentEventsDisplayLimit, DateTime.Now).ToList();

		var summary = DashboardSummaryBuilder.Build(state);

		// Galnet: at most one fetch an hour, only while the dashboard is in use; the cached
		// articles show at once
		if (_galnet is not null)
		{
			_galnet.RefreshIfDue();
			var articles = _galnet.Articles;
			if (!ReferenceEquals(articles, _newsShown))
			{
				_newsShown = articles;
				RunOnUIThread(() => ShowNews(articles, keepPlace: true));
			}
		}

		// The minute timer refreshes this too, so the session time moves on
		var thisSession = SessionDisplay.From(state.Session, DateTime.UtcNow, _unsold);
		if (_unsold is { UnsoldOrganicValue: null } && Interlocked.Exchange(ref _unsoldRequested, 1) == 0)
			_ = RefreshUnsoldAsync(_unsold);

		var ranks = state.Ranks;
		List<RankDTO>? rankRows = null;

		string? topRank = null;

		if (!ReferenceEquals(ranks, _lastRanks))
		{
			rankRows = ranks is null ? [] : BuildRanks(ranks);
			topRank = DashboardSummaryBuilder.TopRank(rankRows);
			_lastRanks = ranks;
		}

		// StateChanged is raised on the watcher thread; bound collections must change on the UI thread.
		RunOnUIThread(() =>
		{
			Summary = summary;
			ThisSession = thisSession;

			if (rankRows is not null)
			{
				Ranks = new ObservableCollection<RankDTO>(rankRows);
				TopRank = topRank!;
			}

			Signals.ReplaceAll(signals);
			RecentEvents.ReplaceAll(recentEvents);

			OnPropertyChanged(nameof(HasSignals));
			OnPropertyChanged(nameof(SignalCount));
			OnPropertyChanged(nameof(HasRecentEvents));
		});
	}

	// First read of the carried value; later ones follow the evaluator's own changes
	private static async Task RefreshUnsoldAsync(IUnsoldDataService unsold)
	{
		try
		{
			await unsold.RefreshAsync();
		}
		catch (Exception ex)
		{
			Debug.WriteLine($"Unsold value read failed: {ex}");
		}
	}

	private static ushort GetMaxRank<TEnum>()
		where TEnum : struct, Enum => Enum.GetValues<TEnum>().Select(x => Convert.ToUInt16(x, CultureInfo.InvariantCulture)).Max();

	private static List<RankDTO> BuildRanks(RankEvent rank) =>
	[
		new()
		{
			Name = "Combat",
			Value = rank.Combat,
			Maximum = MaxCombat,
			Level = ((CombatRankEnum)rank.Combat).GetDisplayName()
		},
		new()
		{
			Name = "Trade",
			Value = rank.Trade,
			Maximum = MaxTrade,
			Level = ((TradeRankEnum)rank.Trade).GetDisplayName()
		},
		new()
		{
			Name = "Explore",
			Value = rank.Explore,
			Maximum = MaxExplore,
			Level = ((ExploreRankEnum)rank.Explore).GetDisplayName()
		},
		new()
		{
			Name = "Soldier",
			Value = rank.Soldier,
			Maximum = MaxSoldier,
			Level = ((SoldierRankEnum)rank.Soldier).GetDisplayName()
		},
		new()
		{
			Name = "Exobiologist",
			Value = rank.Exobiologist,
			Maximum = MaxExobiologist,
			Level = ((ExobiologistRankEnum)rank.Exobiologist).GetDisplayName()
		},
		new()
		{
			Name = "CQC",
			Value = rank.CQC,
			Maximum = MaxCqc,
			Level = ((CQCRankEnum)rank.CQC).GetDisplayName()
		},
		new()
		{
			Name = "Empire",
			Value = rank.Empire,
			Maximum = MaxEmpire,
			Level = ((EmpireRankEnum)rank.Empire).GetDisplayName()
		},
		new()
		{
			Name = "Federation",
			Value = rank.Federation,
			Maximum = MaxFederation,
			Level = ((FederationRankEnum)rank.Federation).GetDisplayName()
		}
	];
}