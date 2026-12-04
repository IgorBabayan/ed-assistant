namespace ED.Assistant.Application.Overlay;

/// <summary>Keeps <see cref="OverlayState"/> between runs.</summary>
public interface IOverlayStateStore
{
	OverlayState Load();

	/// <summary>Saved in the background; the latest call wins.</summary>
	void Save(OverlayState state);
}
