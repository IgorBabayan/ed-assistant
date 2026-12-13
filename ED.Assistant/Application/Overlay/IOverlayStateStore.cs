namespace ED.Assistant.Application.Overlay;

/// <summary>Keeps <see cref="OverlayState"/> between runs.</summary>
public interface IOverlayStateStore
{
	OverlayState Load();

	/// <summary>Saved in the background; the latest call wins.</summary>
	void Save(OverlayState state);
}

/// <summary>The exobiology &amp; explorer popup's own place, opacity, pin and open state.</summary>
public interface IExplorationOverlayStateStore : IOverlayStateStore;
