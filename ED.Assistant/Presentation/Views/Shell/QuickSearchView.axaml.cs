using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ED.Assistant.Presentation.ViewModels.Shell;

namespace ED.Assistant.Presentation.Views.Shell;

/// <summary>Keyboard and focus handling of the quick search; the search itself is <see cref="QuickSearchViewModel"/>.</summary>
public partial class QuickSearchView : UserControl
{
	public QuickSearchView()
	{
		InitializeComponent();

		// Tunnel: the text box would use Up / Down / Enter itself
		SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
		Overlay.AddHandler(KeyDownEvent, OnOverlayKeyDown);
		Overlay.PointerPressed += OnOverlayPointerPressed;
		Overlay.PropertyChanged += OnOverlayPropertyChanged;
	}

	private QuickSearchViewModel? Search => DataContext as QuickSearchViewModel;

	private void OnOverlayPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
	{
		if (e.Property != IsVisibleProperty || !Overlay.IsVisible)
			return;

		// Once laid out: a control that isn't measured yet can't take the focus
		Dispatcher.UIThread.Post(() =>
		{
			ResultsScroll.Offset = default;
			SearchBox.Focus();
			SearchBox.SelectAll();
		}, DispatcherPriority.Loaded);
	}

	private void OnOverlayPointerPressed(object? sender, PointerPressedEventArgs e)
	{
		// A click on the dimmed backdrop, not on the palette
		if (!ReferenceEquals(e.Source, Overlay))
			return;

		Search?.Close();
		e.Handled = true;
	}

	private void OnOverlayKeyDown(object? sender, KeyEventArgs e)
	{
		if (e.Key != Key.Escape)
			return;

		Search?.Close();
		e.Handled = true;
	}

	private void OnSearchKeyDown(object? sender, KeyEventArgs e)
	{
		if (Search is not { } search)
			return;

		switch (e.Key)
		{
			case Key.Escape:
				search.Close();
				break;
			case Key.Down:
				search.MoveSelection(1);
				BringSelectedIntoView(search);
				break;
			case Key.Up:
				search.MoveSelection(-1);
				BringSelectedIntoView(search);
				break;
			case Key.Enter:
				search.ActivateSelected();
				break;
			default:
				return;
		}

		e.Handled = true;
	}

	private void BringSelectedIntoView(QuickSearchViewModel search)
	{
		if (search.SelectedIndex >= 0)
			ResultsList.ContainerFromIndex(search.SelectedIndex)?.BringIntoView();
	}
}
