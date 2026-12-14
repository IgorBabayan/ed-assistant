using Avalonia.Platform;
using ED.Assistant.Presentation.ViewModels.Overlay;
using ED.Assistant.Presentation.Views.Overlay;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Application.Overlay;

/// <summary>The overlay: route, sampling, the blocks of the app and its plugins, the session. Centred the first time.</summary>
internal sealed class OverlayService(IServiceProvider services, IOverlayStateStore store, IOverlayClickThrough? clickThrough = null)
	: OverlayWindowService(store, clickThrough)
{
	protected override Window CreateWindow(IOverlayWindowViewModel viewModel) => new OverlayWindow { DataContext = viewModel };

	protected override IOverlayWindowViewModel CreateViewModel() => services.GetRequiredService<OverlayViewModel>();

	protected override PixelPoint DefaultPosition(Window window, Screen primary) =>
		OverlayPlacement.Center(primary.WorkingArea, window.Bounds.Size, primary.Scaling);
}
