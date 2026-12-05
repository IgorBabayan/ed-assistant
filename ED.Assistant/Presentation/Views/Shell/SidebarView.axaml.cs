using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ED.Assistant.Presentation.ViewModels.Shell;

namespace ED.Assistant.Presentation.Views.Shell;

/// <summary>
/// The view-only parts of the sidebar: rail flyouts on hover / click, and drag-and-drop of favorites.
/// Everything else is bound to <see cref="SidebarViewModel"/>.
/// </summary>
public partial class SidebarView : UserControl
{
	/// <summary>A rail flyout opens once the pointer rests on its icon: sweeping over the rail opens none.</summary>
	internal static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(150);

	/// <summary>Pixels the pointer moves before a press on a favorite becomes a drag.</summary>
	internal const double DragThreshold = 4;

	private readonly DispatcherTimer _hoverTimer = new() { Interval = HoverDelay };
	private Button? _hoverTarget;
	private PopupFlyoutBase? _openFlyout;

	private NavigationItemViewModel? _pressedFavorite;
	private Point _pressPoint;
	private bool _isDragging;

	public SidebarView()
	{
		InitializeComponent();

		_hoverTimer.Tick += OnHoverTimerTick;

		// Tunnel: the page buttons handle the press themselves
		FavoritesList.AddHandler(PointerPressedEvent, OnFavoritePointerPressed, RoutingStrategies.Tunnel);
		FavoritesList.AddHandler(PointerMovedEvent, OnFavoritePointerMoved, RoutingStrategies.Tunnel);
		FavoritesList.AddHandler(PointerReleasedEvent, OnFavoritePointerReleased, RoutingStrategies.Tunnel);
		FavoritesList.AddHandler(PointerCaptureLostEvent, OnFavoriteCaptureLost, RoutingStrategies.Direct);
	}

	private SidebarViewModel? Sidebar => DataContext as SidebarViewModel;

	protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
	{
		_hoverTimer.Stop();
		_hoverTarget = null;
		_openFlyout?.Hide();
		_openFlyout = null;
		base.OnDetachedFromVisualTree(e);
	}

	// Rail flyouts

	private void OnRailPointerEntered(object? sender, PointerEventArgs e)
	{
		if (sender is not Button button)
			return;

		_hoverTarget = button;
		_hoverTimer.Stop();
		_hoverTimer.Start();
	}

	private void OnRailPointerExited(object? sender, PointerEventArgs e)
	{
		if (!ReferenceEquals(sender, _hoverTarget))
			return;

		_hoverTimer.Stop();
		_hoverTarget = null;
	}

	private void OnHoverTimerTick(object? sender, EventArgs e)
	{
		_hoverTimer.Stop();
		if (_hoverTarget is { IsPointerOver: true } button)
			ShowRailFlyout(button, FlyoutShowMode.TransientWithDismissOnPointerMoveAway);
	}

	private void OnRailGroupClick(object? sender, RoutedEventArgs e)
	{
		_hoverTimer.Stop();
		if (sender is Button button)
			ShowRailFlyout(button, FlyoutShowMode.Standard);
	}

	private void OnFlyoutItemClick(object? sender, RoutedEventArgs e)
	{
		// Read the page first: once the flyout is closed its content has no DataContext any more
		var page = (sender as StyledElement)?.DataContext as NavigationItemViewModel;
		e.Handled = true;

		_openFlyout?.Hide();
		_openFlyout = null;

		Navigate(page);
	}

	/// <summary>Runs the page's navigation command; nothing for a missing page or one that can't open now.</summary>
	internal static bool Navigate(NavigationItemViewModel? page)
	{
		if (page?.Command is not { } command || !command.CanExecute(null))
			return false;

		command.Execute(null);
		return true;
	}

	private void ShowRailFlyout(Button button, FlyoutShowMode mode)
	{
		if (FlyoutBase.GetAttachedFlyout(button) is not PopupFlyoutBase flyout || flyout.IsOpen)
			return;

		if (_openFlyout is { IsOpen: true } previous && !ReferenceEquals(previous, flyout))
			previous.Hide();

		flyout.ShowMode = mode;
		flyout.ShowAt(button);
		_openFlyout = flyout;
	}

	// Favorites drag and drop

	private void OnFavoritePointerPressed(object? sender, PointerPressedEventArgs e)
	{
		ResetDrag();
		if (!e.GetCurrentPoint(FavoritesList).Properties.IsLeftButtonPressed)
			return;

		_pressedFavorite = (e.Source as StyledElement)?.DataContext as NavigationItemViewModel;
		_pressPoint = e.GetPosition(FavoritesList);
	}

	private void OnFavoritePointerMoved(object? sender, PointerEventArgs e)
	{
		if (_pressedFavorite is null || Sidebar is not { } sidebar)
			return;

		var point = e.GetPosition(FavoritesList);
		if (!_isDragging)
		{
			if (!e.GetCurrentPoint(FavoritesList).Properties.IsLeftButtonPressed)
			{
				ResetDrag();
				return;
			}

			if (Math.Abs(point.Y - _pressPoint.Y) < DragThreshold)
				return;

			// From now on the list gets the pointer: the page button loses it and won't click on release
			_isDragging = true;
			e.Pointer.Capture(FavoritesList);
			FavoritesList.Classes.Add("dragging");
		}

		e.Handled = true;
		var from = sidebar.Favorites.IndexOf(_pressedFavorite);
		var to = IndexAt(point.Y);
		if (from >= 0 && to >= 0)
			sidebar.MoveFavorite(from, to);
	}

	private void OnFavoritePointerReleased(object? sender, PointerReleasedEventArgs e)
	{
		if (!_isDragging)
		{
			ResetDrag();
			return;
		}

		e.Handled = true;
		e.Pointer.Capture(null);
		EndDrag();
	}

	private void OnFavoriteCaptureLost(object? sender, PointerCaptureLostEventArgs e)
	{
		if (_isDragging)
			EndDrag();
	}

	private void EndDrag()
	{
		var dragged = _isDragging;
		ResetDrag();
		if (dragged)
			Sidebar?.CommitFavoriteOrder();
	}

	private void ResetDrag()
	{
		_pressedFavorite = null;
		_isDragging = false;
		FavoritesList.Classes.Remove("dragging");
	}

	/// <summary>The favorite under <paramref name="y"/> (list coordinates); the first / last one beyond the ends.</summary>
	private int IndexAt(double y)
	{
		var count = FavoritesList.ItemCount;
		for (var i = 0; i < count; i++)
		{
			if (FavoritesList.ContainerFromIndex(i) is not { } container)
				continue;

			var top = container.TranslatePoint(default, FavoritesList)?.Y ?? 0;
			if (y < top + container.Bounds.Height)
				return i;
		}

		return count - 1;
	}
}
