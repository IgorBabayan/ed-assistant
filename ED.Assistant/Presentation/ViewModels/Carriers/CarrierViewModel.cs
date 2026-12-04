using Avalonia.Threading;
using ED.Assistant.Domain.Carriers;
using ED.Assistant.Presentation.Helpers.Carriers;
using ThreadingTimer = System.Threading.Timer;

namespace ED.Assistant.Presentation.ViewModels.Carriers;

/// <summary>
/// The Carrier page: where the fleet carrier is, its tritium, bank and space, and the jump it has
/// scheduled with a countdown. Rebuilt when a carrier event arrives, and once a minute for the
/// countdown (only while the page is on screen).
/// </summary>
public partial class CarrierViewModel : LoadableViewModel
{
	private static readonly TimeSpan ClockRefresh = TimeSpan.FromMinutes(1);

	private readonly ThreadingTimer _clock;

	private volatile FleetCarrier? _lastCarrier;
	private long _lastMinute = -1;

	[ObservableProperty]
	public partial CarrierDisplay Display { get; private set; } = CarrierDisplay.Empty;

	public CarrierViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache) : base(journalLoader, stateStore, memoryCache)
	{
		// Invalidate only refreshes the page on screen; otherwise it just marks it stale
		_clock = new ThreadingTimer(_ => Invalidate(), null, ClockRefresh, ClockRefresh);
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var carrier = state.Carrier;
		var now = DateTime.UtcNow;
		var minute = now.Ticks / TimeSpan.TicksPerMinute;
		if (_lastMinute >= 0 && ReferenceEquals(carrier, _lastCarrier) && minute == Interlocked.Read(ref _lastMinute))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		var display = CarrierDisplay.From(carrier, now);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(carrier, display, now));
	}

	/// <summary>Shows <paramref name="carrier"/> as of <paramref name="utcNow"/>. Tests call it directly.</summary>
	internal void Apply(FleetCarrier? carrier, DateTime utcNow) => Apply(carrier, CarrierDisplay.From(carrier, utcNow), utcNow);

	private void Apply(FleetCarrier? carrier, CarrierDisplay display, DateTime utcNow)
	{
		Display = display;
		_lastCarrier = carrier;
		Interlocked.Exchange(ref _lastMinute, utcNow.Ticks / TimeSpan.TicksPerMinute);
	}

	protected override void OnDispose()
	{
		_clock.Dispose();
		base.OnDispose();
	}
}
