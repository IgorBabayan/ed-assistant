namespace ED.Assistant.Plugins;

/// <summary>
/// A short block a plugin adds to the overlay (the compact always-on-top window). Register
/// implementations in <see cref="IPlugin.ConfigureServices"/> as <see cref="IPluginOverlaySection"/>.
/// The host reads <see cref="Current"/> when the overlay opens and on every <see cref="Changed"/>,
/// and listens only while the overlay is open, so a closed overlay costs the plugin nothing.
/// </summary>
public interface IPluginOverlaySection
{
    /// <summary>What to show now; null hides the block.</summary>
    PluginOverlayContent? Current { get; }

    /// <summary>Raised, on any thread, when <see cref="Current"/> changes.</summary>
    event EventHandler? Changed;
}

/// <summary>One overlay block, laid out like the host's own: a heading, a bold line, muted lines.</summary>
/// <param name="Title">Small caps heading, such as "EXPEDITION".</param>
/// <param name="Headline">The bold line.</param>
/// <param name="Lines">Muted lines under it; keep them short, the overlay is narrow.</param>
/// <param name="CopyHeadline">A click copies the headline (a system name, to paste into the galaxy map).</param>
public sealed record PluginOverlayContent(
    string Title,
    string Headline,
    IReadOnlyList<string> Lines,
    bool CopyHeadline = false);
