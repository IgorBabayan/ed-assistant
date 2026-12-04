namespace ED.Assistant.Application.Evaluation;

/// <summary>What the organic samples carried and not yet sold are worth: lost on death.</summary>
public interface IUnsoldDataService
{
	/// <summary>Credits, or null until first read from the database.</summary>
	decimal? UnsoldOrganicValue { get; }

	/// <summary>Raised on a background thread when the value changed.</summary>
	event EventHandler? Changed;

	/// <summary>Reads the value again (after an evaluator sync or import it happens on its own).</summary>
	Task RefreshAsync(CancellationToken cancellationToken = default);
}
