using System.Globalization;
using Avalonia.Threading;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Application.Route;
using ED.Assistant.Presentation.Helpers.Dashboard;
using ED.Assistant.Presentation.Helpers.Overlay;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Presentation.ViewModels.Overlay;

/// <summary>
/// The compact always-on-top window: current system and its biology, the next jump and fuel, the
/// sample distance, and the session's earnings and unsold data. It listens only while shown
/// (<see cref="Activate"/> / <see cref="Deactivate"/>), and the same display records as the
/// dashboard are built once per change; an unchanged one isn't posted to the UI thread.
/// </summary>
public sealed partial class OverlayViewModel : ObservableObject, IDisposable
{
	private static readonly TimeSpan ClockRefresh = TimeSpan.FromMinutes(1);

	private readonly IJournalStateStore _stateStore;
	private readonly IOverlayStateStore _overlayState;
	private readonly IRouteTracker? _routeTracker;
	private readonly ISampleDistanceTracker? _sampleTracker;
	private readonly IUnsoldDataService? _unsold;
	private ThreadingTimer? _clock;
	private bool _isActive;

	[ObservableProperty]
	public partial OverlaySystemDisplay CurrentSystem { get; private set; } = OverlaySystemDisplay.Waiting;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(NextJump))]
	public partial RouteDisplay Route { get; private set; } = RouteDisplay.Hidden;

	[ObservableProperty]
	public partial SampleDistanceDisplay Sample { get; private set; } = SampleDistanceDisplay.Hidden;

	[ObservableProperty]
	public partial SessionDisplay Session { get; private set; } = SessionDisplay.Hidden;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(OpacityText))]
	public partial double Opacity { get; private set; } = OverlayState.DefaultOpacity;

	/// <summary>"Next: Sirius (A · Scoop)".</summary>
	public string NextJump => Route.Upcoming.Count > 0
		? $"Next: {Route.Upcoming[0].Name} ({Route.Upcoming[0].Label})"
		: string.Empty;

	/// <summary>"90%": the opacity button's tooltip.</summary>
	public string OpacityText => $"Opacity {(Opacity * 100).ToString("0", CultureInfo.InvariantCulture)}%";

	public OverlayViewModel(IJournalStateStore stateStore, IOverlayStateStore overlayState,
		IRouteTracker? routeTracker = null, ISampleDistanceTracker? sampleTracker = null, IUnsoldDataService? unsold = null)
	{
		_stateStore = stateStore;
		_overlayState = overlayState;
		_routeTracker = routeTracker;
		_sampleTracker = sampleTracker;
		_unsold = unsold;
		Opacity = overlayState.Load().Opacity;
	}

	/// <summary>Starts following the game: called when the window opens.</summary>
	public void Activate()
	{
		if (_isActive)
			return;
		_isActive = true;

		_stateStore.StateChanged += OnStateChanged;
		if (_routeTracker is not null)
			_routeTracker.ProgressChanged += OnRouteChanged;
		if (_sampleTracker is not null)
			_sampleTracker.ProgressChanged += OnSampleChanged;
		if (_unsold is not null)
			_unsold.Changed += OnUnsoldChanged;

		Route = RouteDisplay.From(_routeTracker?.Current);
		Sample = SampleDistanceDisplay.From(_sampleTracker?.Current);
		Apply(_stateStore.CurrentState);
		_clock = new ThreadingTimer(_ => Apply(_stateStore.CurrentState), null, ClockRefresh, ClockRefresh);
	}

	/// <summary>Stops listening: called when the window closes, so a closed overlay costs nothing.</summary>
	public void Deactivate()
	{
		if (!_isActive)
			return;
		_isActive = false;

		_stateStore.StateChanged -= OnStateChanged;
		if (_routeTracker is not null)
			_routeTracker.ProgressChanged -= OnRouteChanged;
		if (_sampleTracker is not null)
			_sampleTracker.ProgressChanged -= OnSampleChanged;
		if (_unsold is not null)
			_unsold.Changed -= OnUnsoldChanged;
		_clock?.Dispose();
		_clock = null;
	}

	public void Dispose() => Deactivate();

	[RelayCommand]
	private void CycleOpacity()
	{
		var state = _overlayState.Load();
		var next = state.NextOpacity();
		_overlayState.Save(state with { Opacity = next });
		Opacity = next;
	}

	/// <summary>Builds the system and session lines; posts them only when they changed.</summary>
	internal void Apply(JournalState state)
	{
		var system = OverlaySystemDisplay.From(state);
		var session = SessionDisplay.From(state.Session, DateTime.UtcNow, _unsold?.UnsoldOrganicValue);
		if (system == CurrentSystem && session == Session)
			return;

		OnUIThread(() =>
		{
			CurrentSystem = system;
			Session = session;
		});
	}

	private void OnStateChanged(object? sender, JournalState state) => Apply(state);

	private void OnUnsoldChanged(object? sender, EventArgs e) => Apply(_stateStore.CurrentState);

	private void OnRouteChanged(object? sender, RouteProgress? progress)
	{
		var display = RouteDisplay.From(progress);
		OnUIThread(() => Route = display);
	}

	private void OnSampleChanged(object? sender, SampleProgress? progress)
	{
		var display = SampleDistanceDisplay.From(progress);
		OnUIThread(() => Sample = display);
	}

	/// <summary>Runs a change of bound properties on the UI thread; tests run it inline.</summary>
	internal Action<Action> OnUIThread { get; set; } = Post;

	private static void Post(Action action)
	{
		if (Dispatcher.UIThread.CheckAccess())
			action();
		else
			Dispatcher.UIThread.Post(action);
	}
}
