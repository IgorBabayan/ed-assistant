using Avalonia.Platform;
using ED.Assistant.Presentation.ViewModels.Overlay;
using ED.Assistant.Presentation.Views.Overlay;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Application.Overlay;

/// <summary>Opens and closes the exobiology &amp; explorer popup (the current system's planets).</summary>
public interface IExplorationOverlayService : IOverlayService;

/// <summary>The exobiology &amp; explorer popup. In the top left corner of the main screen the first time.</summary>
internal sealed class ExplorationOverlayService(IServiceProvider services, IExplorationOverlayStateStore store,
	IOverlayClickThrough? clickThrough = null)
	: OverlayWindowService(store, clickThrough), IExplorationOverlayService
{
	protected override Window CreateWindow(IOverlayWindowViewModel viewModel) => new ExplorationOverlayWindow { DataContext = viewModel };

	protected override IOverlayWindowViewModel CreateViewModel() => services.GetRequiredService<ExplorationOverlayViewModel>();

	protected override PixelPoint DefaultPosition(Window window, Screen primary) => OverlayPlacement.TopLeft(primary.WorkingArea);
}
