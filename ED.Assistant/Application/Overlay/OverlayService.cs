using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using ED.Assistant.Presentation.ViewModels.Overlay;
using ED.Assistant.Presentation.Views.Overlay;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Application.Overlay;

/// <summary>
/// Owns the overlay window. Closing it (toolbar button or its title bar) is remembered; when the main
/// window closes the overlay closes with it but stays "open" for the next start, so the app
/// still exits with its last window and the overlay comes back where it was.
/// </summary>
internal sealed class OverlayService : IOverlayService
{
	private readonly IServiceProvider _services;
	private readonly IOverlayStateStore _store;

	private OverlayWindow? _window;
	private OverlayViewModel? _viewModel;
	private bool _closingWithApp;
	private bool _mainWindowHooked;

	public OverlayService(IServiceProvider services, IOverlayStateStore store)
	{
		_services = services;
		_store = store;
	}

	public bool IsOpen => _window is not null;

	public event EventHandler? IsOpenChanged;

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
			// After the main window is up: the overlay must not become the app's first window
			Dispatcher.UIThread.Post(Open, DispatcherPriority.Background);
	}

	private void Open()
	{
		if (_window is not null)
			return;

		var viewModel = ViewModel();
		var state = _store.Load();
		var window = new OverlayWindow { DataContext = viewModel };
		if (state.HasPosition)
		{
			window.WindowStartupLocation = WindowStartupLocation.Manual;
			window.Position = new PixelPoint(state.X!.Value, state.Y!.Value);
		}

		window.Opened += OnOpened;
		window.PositionChanged += OnPositionChanged;
		window.Closed += OnClosed;

		_window = window;
		_closingWithApp = false;
		viewModel.Activate();
		window.Show();

		_store.Save(_store.Load() with { IsOpen = true });
		HookMainWindow();
		IsOpenChanged?.Invoke(this, EventArgs.Empty);
	}

	private OverlayViewModel ViewModel()
	{
		if (_viewModel is not null)
			return _viewModel;

		return _viewModel = _services.GetRequiredService<OverlayViewModel>();
	}

	// A saved place on a monitor that is gone: back to the middle of the main screen
	private static void OnOpened(object? sender, EventArgs e)
	{
		if (sender is OverlayWindow window && window.Screens.ScreenFromPoint(window.Position) is null)
		{
			var screen = window.Screens.Primary;
			if (screen is not null)
				window.Position = new PixelPoint(
					screen.WorkingArea.X + (screen.WorkingArea.Width - (int)(window.Bounds.Width * screen.Scaling)) / 2,
					screen.WorkingArea.Y + (screen.WorkingArea.Height - (int)(window.Bounds.Height * screen.Scaling)) / 2);
		}
	}

	// Saved in the background; only the last position of a drag reaches the disk
	private void OnPositionChanged(object? sender, PixelPointEventArgs e) =>
		_store.Save(_store.Load() with { X = e.Point.X, Y = e.Point.Y });

	private void OnClosed(object? sender, EventArgs e)
	{
		if (sender is OverlayWindow window)
		{
			window.Opened -= OnOpened;
			window.PositionChanged -= OnPositionChanged;
			window.Closed -= OnClosed;
		}

		_viewModel?.Deactivate();
		_window = null;

		if (!_closingWithApp)
			_store.Save(_store.Load() with { IsOpen = false });
		IsOpenChanged?.Invoke(this, EventArgs.Empty);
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
