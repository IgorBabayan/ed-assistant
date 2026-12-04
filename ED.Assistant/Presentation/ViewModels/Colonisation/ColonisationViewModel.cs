using Avalonia.Threading;
using ED.Assistant.Domain.Colonisation;
using ED.Assistant.Presentation.Helpers.Colonisation;

namespace ED.Assistant.Presentation.ViewModels.Colonisation;

/// <summary>
/// The Colonisation page: the construction sites seen, and for the one selected its progress, the
/// commodities still needed and the trips left at the ship's cargo capacity. Rebuilt only when a
/// colonisation event arrives or the ship changes; the selection survives the rebuilds.
/// </summary>
public partial class ColonisationViewModel : LoadableViewModel
{
	private volatile ColonisationLog? _lastLog;
	private int _lastCapacity = -1;
	private ColonisationLog _log = ColonisationLog.Empty;
	private int _capacity;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasProjects))]
	public partial IReadOnlyList<ProjectRow> Projects { get; private set; } = [];

	[ObservableProperty]
	public partial ProjectRow? SelectedProject { get; set; }

	[ObservableProperty]
	public partial ProjectDetail Detail { get; private set; } = ProjectDetail.Empty;

	/// <summary>"Claimed: …"; empty without claims.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(HasClaims))]
	public partial string Claims { get; private set; } = string.Empty;

	public bool HasProjects => Projects.Count > 0;
	public bool HasClaims => Claims.Length > 0;

	public ColonisationViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache) : base(journalLoader, stateStore, memoryCache)
	{
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var log = state.Colonisation;
		var capacity = state.Ship?.CargoCapacity ?? 0;
		if (ReferenceEquals(log, _lastLog) && capacity == Volatile.Read(ref _lastCapacity))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		var rows = ColonisationDisplay.Rows(log);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(log, capacity, rows));
	}

	/// <summary>Shows <paramref name="log"/>. Tests call it directly.</summary>
	internal void Apply(ColonisationLog log, int cargoCapacity) => Apply(log, cargoCapacity, ColonisationDisplay.Rows(log));

	private void Apply(ColonisationLog log, int capacity, IReadOnlyList<ProjectRow> rows)
	{
		var selected = SelectedProject?.MarketId;
		_log = log;
		_capacity = capacity;
		Projects = rows;
		Claims = ColonisationDisplay.Claims(log);
		// Keep the site the commander picked; otherwise the one being worked on
		SelectedProject = rows.FirstOrDefault(r => r.MarketId == selected) ?? rows.FirstOrDefault();
		// Same row as before: the change handler didn't run, the figures may still have moved
		Detail = ProjectDetail.From(SelectedProject is { } row ? log.Find(row.MarketId) : null, capacity);
		_lastLog = log;
		Volatile.Write(ref _lastCapacity, capacity);
	}

	partial void OnSelectedProjectChanged(ProjectRow? value) =>
		Detail = ProjectDetail.From(value is null ? null : _log.Find(value.MarketId), _capacity);
}
