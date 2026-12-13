using ED.Assistant.Application.Path;

namespace ED.Assistant.Application.Overlay;

/// <summary><see cref="IExplorationOverlayStateStore"/> in "exploration-overlay.json", apart from the overlay's file.</summary>
internal sealed class ExplorationOverlayStateStore : OverlayStateStore, IExplorationOverlayStateStore
{
	internal new const string FileName = "exploration-overlay.json";

	public ExplorationOverlayStateStore(IPathFinder pathFinder) : base(PathFor(pathFinder, FileName)) { }

	internal ExplorationOverlayStateStore(string path) : base(path) { }
}
