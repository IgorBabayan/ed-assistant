using Avalonia.Threading;
using ED.Assistant.Domain.Combat;
using ED.Assistant.Presentation.Helpers.Combat;

namespace ED.Assistant.Presentation.ViewModels.Combat;

/// <summary>
/// The Combat page: unclaimed bounties and combat bonds by faction and where to cash them in,
/// the kills and the vouchers cashed in this session. Rebuilt only when a voucher changes.
/// </summary>
public partial class CombatViewModel : LoadableViewModel
{
	private volatile CombatLedger? _lastLedger;
	private long _lastRedeemed = -1;

	[ObservableProperty]
	public partial CombatDisplay Display { get; private set; } = CombatDisplay.Empty;

	public CombatViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache) : base(journalLoader, stateStore, memoryCache)
	{
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var ledger = state.Combat;
		var redeemed = state.Session?.CombatEarnings ?? 0;
		if (ReferenceEquals(ledger, _lastLedger) && redeemed == Interlocked.Read(ref _lastRedeemed))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		var display = CombatDisplay.From(ledger, redeemed);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(ledger, redeemed, display));
	}

	/// <summary>Shows <paramref name="ledger"/>. Tests call it directly.</summary>
	internal void Apply(CombatLedger ledger, long redeemed) => Apply(ledger, redeemed, CombatDisplay.From(ledger, redeemed));

	private void Apply(CombatLedger ledger, long redeemed, CombatDisplay display)
	{
		Display = display;
		_lastLedger = ledger;
		Interlocked.Exchange(ref _lastRedeemed, redeemed);
	}
}
