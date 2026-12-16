using Avalonia.Interactivity;

namespace ED.Assistant.Presentation.Views.Overlay;

public partial class OverlayTitleBar : UserControl
{
	public OverlayTitleBar() => InitializeComponent();

	// The overlay services remember a closed window themselves, whichever way it was closed
	private void OnCloseClick(object? sender, RoutedEventArgs e) => (TopLevel.GetTopLevel(this) as Window)?.Close();
}
