using System.Globalization;
using Avalonia.Threading;
using ED.Assistant.Application.Overlay;
using ED.Assistant.Presentation.Helpers.Overlay;

namespace ED.Assistant.Presentation.ViewModels.Overlay;

/// <summary>
/// What the overlay windows share: the title bar (system, bio-signals, planets), the opacity and the pin
/// (kept above the game), each saved in the window's own state file.
/// </summary>
public abstract partial class OverlayWindowViewModel : ObservableObject, IOverlayWindowViewModel, IDisposable
{
	private readonly IOverlayStateStore _store;

	protected OverlayWindowViewModel(IOverlayStateStore store)
	{
		_store = store;
		var saved = store.Load();
		Opacity = saved.Opacity;
		IsPinned = saved.IsPinned;
	}

	/// <summary>The title bar: system name and its counts.</summary>
	[ObservableProperty]
	public partial OverlaySystemDisplay CurrentSystem { get; protected set; } = OverlaySystemDisplay.Waiting;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(OpacityText))]
	public partial double Opacity { get; private set; } = OverlayState.DefaultOpacity;

	/// <summary>"Opacity 90%": the opacity button's tooltip.</summary>
	public string OpacityText => $"Opacity {(Opacity * 100).ToString("0", CultureInfo.InvariantCulture)}%";

	/// <summary>Kept above the game's window; the pin button toggles it.</summary>
	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(PinText))]
	public partial bool IsPinned { get; private set; } = true;

	/// <summary>The pin button's tooltip.</summary>
	public string PinText => IsPinned ? "Unpin: let other windows cover it" : "Pin: keep it above other windows";

	public abstract void Activate();

	public abstract void Deactivate();

	public virtual void Dispose()
	{
		Deactivate();
		GC.SuppressFinalize(this);
	}

	[RelayCommand]
	private void TogglePin()
	{
		var next = !IsPinned;
		_store.Save(_store.Load() with { IsPinned = next });
		IsPinned = next;
	}

	[RelayCommand]
	private void CycleOpacity()
	{
		var state = _store.Load();
		var next = state.NextOpacity();
		_store.Save(state with { Opacity = next });
		Opacity = next;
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
