namespace ED.Assistant.Application.Overlay;

/// <summary>Opens and closes the always-on-top overlay window.</summary>
public interface IOverlayService
{
	bool IsOpen { get; }

	/// <summary>Raised on the UI thread when the overlay opens or closes.</summary>
	event EventHandler? IsOpenChanged;

	/// <summary>Opens or closes it; the choice is kept for the next start.</summary>
	void Toggle();

	/// <summary>At start: opens it again if it was open when the app last closed.</summary>
	void RestoreIfWasOpen();
}
