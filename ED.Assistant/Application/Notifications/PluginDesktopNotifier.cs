using ED.Assistant.Plugins;

namespace ED.Assistant.Application.Notifications;

/// <summary>
/// The desktop notifier the app uses: the one of the last loaded plugin that registered an
/// <see cref="IDesktopNotifier"/> (Noctalia, for example), otherwise the platform default. Follows plugins being
/// loaded and unloaded while the app runs.
/// </summary>
internal sealed class PluginDesktopNotifier : IDesktopNotifier, IDisposable
{
	private readonly IDesktopNotifier _fallback;
	private readonly IPluginRuntime? _runtime;
	private IDesktopNotifier? _plugin;

	public PluginDesktopNotifier(IDesktopNotifier fallback, IPluginRuntime? runtime)
	{
		_fallback = fallback;
		_runtime = runtime;
		if (_runtime is null)
			return;

		Refresh();
		_runtime.Changed += OnRuntimeChanged;
	}

	/// <summary>The notifier <see cref="Show"/> uses now.</summary>
	internal IDesktopNotifier Current => Volatile.Read(ref _plugin) ?? _fallback;

	public void Show(string title, string message) => Current.Show(title, message);

	public void Dispose()
	{
		if (_runtime is not null)
			_runtime.Changed -= OnRuntimeChanged;
	}

	private void OnRuntimeChanged(object? sender, EventArgs e) => Refresh();

	// Plugins are registered after the host: the last one wins, as before
	private void Refresh() => Volatile.Write(ref _plugin, _runtime!.GetServices<IDesktopNotifier>().LastOrDefault());
}
