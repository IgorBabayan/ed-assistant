using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;

namespace ED.Assistant.Application.Overlay;

/// <summary>What an overlay window's view model does while the window is open: it listens only then.</summary>
public interface IOverlayWindowViewModel
{
	/// <summary>Starts following the game: called when the window opens.</summary>
	void Activate();

	/// <summary>Stops listening: called when the window closes, so a closed overlay costs nothing.</summary>
	void Deactivate();
}

/// <summary>
/// Owns one always-on-top window (the overlay, the exobiology &amp; explorer popup). Closing it (toolbar button or
/// its close button) is remembered; when the main window closes it closes with it but stays "open" for the next
/// start, so the app still exits with its last window and the window comes back where it was. While the FSS or
/// the surface scanner is open the window lets the mouse through to the game (<see cref="IOverlayClickThrough"/>);
/// a click on it never takes the focus from the game (<see cref="WindowNoActivate"/>).
/// </summary>
internal abstract class OverlayWindowService : IOverlayService
{
	private readonly IOverlayStateStore _store;
	private readonly IOverlayClickThrough? _clickThrough;

	private Window? _window;
	private IOverlayWindowViewModel? _viewModel;
	private bool _closingWithApp;
	private bool _mainWindowHooked;
	// The window was layered before click-through first changed it: it stays layered when click-through ends
	private bool _wasLayered;

	protected OverlayWindowService(IOverlayStateStore store, IOverlayClickThrough? clickThrough = null)
	{
		_store = store;
		_clickThrough = clickThrough;
	}

	public bool IsOpen => _window is not null;

	public event EventHandler? IsOpenChanged;

	/// <summary>The window, with the view model as its DataContext.</summary>
	protected abstract Window CreateWindow(IOverlayWindowViewModel viewModel);

	/// <summary>The view model, created once and kept between openings.</summary>
	protected abstract IOverlayWindowViewModel CreateViewModel();

	/// <summary>Where the window goes with no saved place (first time, or its monitor is gone).</summary>
	protected abstract PixelPoint DefaultPosition(Window window, Screen primary);

	public void Toggle()
	{
		if (_window is null)
			Open();
		else
			_window.Close();
	}

	public void RestoreIfWasOpen()
	{
		if (_store.Load().IsOpen)
			// After the main window is up: an overlay must not become the app's first window
			Dispatcher.UIThread.Post(Open, DispatcherPriority.Background);
	}

	private void Open()
	{
		if (_window is not null)
			return;

		var viewModel = _viewModel ??= CreateViewModel();
		var state = _store.Load();
		var window = CreateWindow(viewModel);
		window.WindowStartupLocation = WindowStartupLocation.Manual;
		if (state.HasPosition)
			window.Position = new PixelPoint(state.X!.Value, state.Y!.Value);
		else if (window.Screens.Primary is { } primary)
			window.Position = DefaultPosition(window, primary);

		window.Opened += OnOpened;
		window.PositionChanged += OnPositionChanged;
		window.Closed += OnClosed;

		// Before it is shown: the window manager reads the hint when the window maps
		WindowNoActivate.Apply(window);

		_window = window;
		_closingWithApp = false;
		viewModel.Activate();
		window.Show();

		if (_clickThrough is not null)
		{
			_wasLayered = WindowClickThrough.IsLayered(window);
			_clickThrough.Changed += OnClickThroughChanged;
			ApplyClickThrough();
		}

		_store.Save(_store.Load() with { IsOpen = true });
		HookMainWindow();
		IsOpenChanged?.Invoke(this, EventArgs.Empty);
	}

	// Sized now: the default place can use the real size. A saved place on a monitor that is gone: the default too
	private void OnOpened(object? sender, EventArgs e)
	{
		if (sender is not Window window || window.Screens.Primary is not { } primary)
			return;

		if (!_store.Load().HasPosition ||
		    OverlayPlacement.IsOffScreen(window.Position, window.Screens.All.Select(screen => screen.Bounds)))
			window.Position = DefaultPosition(window, primary);
	}

	// Saved in the background; only the last position of a drag reaches the disk
	private void OnPositionChanged(object? sender, PixelPointEventArgs e) =>
		_store.Save(_store.Load() with { X = e.Point.X, Y = e.Point.Y });

	private void OnClosed(object? sender, EventArgs e)
	{
		if (sender is Window window)
		{
			window.Opened -= OnOpened;
			window.PositionChanged -= OnPositionChanged;
			window.Closed -= OnClosed;
		}

		if (_clickThrough is not null)
			_clickThrough.Changed -= OnClickThroughChanged;
		_viewModel?.Deactivate();
		_window = null;

		if (!_closingWithApp)
			_store.Save(_store.Load() with { IsOpen = false });
		IsOpenChanged?.Invoke(this, EventArgs.Empty);
	}

	// From the Status.json thread: the window is changed on the UI thread
	private void OnClickThroughChanged(object? sender, EventArgs e) =>
		Dispatcher.UIThread.Post(ApplyClickThrough);

	private void ApplyClickThrough()
	{
		if (_window is { } window && _clickThrough is not null)
			WindowClickThrough.Apply(window, _clickThrough.IsActive, _wasLayered);
	}

	// The app exits with its last window: the overlay must close with the main one
	private void HookMainWindow()
	{
		if (_mainWindowHooked ||
		    global::Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } main })
			return;

		_mainWindowHooked = true;
		main.Closed += (_, _) =>
		{
			if (_window is null)
				return;
			_closingWithApp = true;
			_window.Close();
		};
	}
}
