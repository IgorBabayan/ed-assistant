using Avalonia.Threading;
using ED.Assistant.Domain.Powerplay;
using ED.Assistant.Presentation.Helpers.Powerplay;

namespace ED.Assistant.Presentation.ViewModels.Powerplay;

/// <summary>
/// The Powerplay page: the pledge, rank and merits (with the way to the next rank), and who holds
/// the current system and how firmly. Rebuilt only when a Powerplay event or a jump arrives.
/// </summary>
public partial class PowerplayViewModel : LoadableViewModel
{
	private volatile PowerplayStatus? _lastStatus;

	[ObservableProperty]
	public partial PowerplayDisplay Display { get; private set; } = PowerplayDisplay.Empty;

	public PowerplayViewModel(IJournalLoaderService journalLoader, IJournalStateStore stateStore,
		IMemoryCache memoryCache) : base(journalLoader, stateStore, memoryCache)
	{
	}

	protected override async Task UpdateFromStateAsync(JournalState state, CancellationToken cancellationToken = default)
	{
		var status = state.Powerplay;
		if (ReferenceEquals(status, _lastStatus))
			return;

		cancellationToken.ThrowIfCancellationRequested();

		var display = PowerplayDisplay.From(status, DateTime.UtcNow);
		await Dispatcher.UIThread.InvokeAsync(() => Apply(status, display));
	}

	/// <summary>Shows <paramref name="status"/> as of <paramref name="utcNow"/>. Tests call it directly.</summary>
	internal void Apply(PowerplayStatus status, DateTime utcNow) => Apply(status, PowerplayDisplay.From(status, utcNow));

	private void Apply(PowerplayStatus status, PowerplayDisplay display)
	{
		Display = display;
		_lastStatus = status;
	}
}
