namespace ED.Assistant.Plugins;

/// <summary>
/// Long-running plugin work. Register implementations in <see cref="IPlugin.ConfigureServices"/>;
/// the host starts each one once per load of the plugin, on a background thread: after the main window is shown,
/// or as soon as the plugin is installed, updated or enabled while the app runs.
/// </summary>
public interface IPluginBackgroundService
{
    /// <param name="cancellationToken">
    /// Cancelled when the app shuts down, or when the plugin is disabled, updated or removed. The host waits a few
    /// seconds for it to stop, then disposes the plugin's services: stop promptly and release files and events.
    /// </param>
    Task StartAsync(CancellationToken cancellationToken);
}
