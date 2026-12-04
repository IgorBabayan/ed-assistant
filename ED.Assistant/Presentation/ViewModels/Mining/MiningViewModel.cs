using Avalonia.Threading;
using ED.Assistant.Domain.Mining;
using ED.Assistant.Presentation.Helpers.Mining;

namespace ED.Assistant.Presentation.ViewModels.Mining;

/// <summary>
/// The Mining page: the last prospect, tons refined (per material and per hour), prospects and
/// limpets since the last login. Rebuilt only when a mining event arrives; every other journal line
/// is skipped by reference.
/// </summary>
public partial class MiningViewModel : LoadableViewModel
{
	private volatile MiningStats? _lastStats;

	[ObservableProperty]
	public partial MiningDisplay Display { get; private set; } = MiningDisplay.Empty;

	public MiningViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache) : base(journalLoader, stateStore, memoryCache)
	{
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var stats = state.Mining;
		if (ReferenceEquals(stats, _lastStats))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		var display = MiningDisplay.From(stats, DateTime.UtcNow);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(stats, display));
	}

	/// <summary>Shows <paramref name="stats"/> as of <paramref name="utcNow"/>. Tests call it directly.</summary>
	internal void Apply(MiningStats stats, DateTime utcNow) => Apply(stats, MiningDisplay.From(stats, utcNow));

	private void Apply(MiningStats stats, MiningDisplay display)
	{
		Display = display;
		_lastStats = stats;
	}
}
