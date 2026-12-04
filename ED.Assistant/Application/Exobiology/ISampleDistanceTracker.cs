using ED.Assistant.Domain.Types;

namespace ED.Assistant.Application.Exobiology;

/// <summary>
/// Remembers where each sample of the current species was taken (from Status.json) and measures
/// how far the commander is from them, so the next sample is taken outside the colony range.
/// </summary>
public interface ISampleDistanceTracker
{
	/// <summary>The species being sampled, or null when none (nothing sampled, or completed).</summary>
	SampleProgress? Current { get; }

	/// <summary>
	/// Raised on a background thread when the species, the sample count, the clear state or the
	/// whole-metre distance changes. Null when tracking ends.
	/// </summary>
	event EventHandler<SampleProgress?>? ProgressChanged;

	/// <summary>Live samples from the journal watcher, in journal order.</summary>
	Task OnSamplesAsync(IEnumerable<SampleAlert> samples, CancellationToken cancellationToken = default);
}
