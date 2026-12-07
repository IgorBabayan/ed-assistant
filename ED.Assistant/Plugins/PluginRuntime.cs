using System.Diagnostics;
using System.IO;
using System.Reflection;
using ED.Assistant.Application.Plugins;
using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Config;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Plugins;

/// <summary>A plugin running now: its <see cref="IPlugin"/> instances and the service container they registered into.</summary>
public sealed class ActivePlugin
{
	internal ActivePlugin(PluginDescriptor descriptor, string directory, IReadOnlyList<IPlugin> plugins,
		ServiceProvider container)
	{
		Descriptor = descriptor;
		Directory = directory;
		Plugins = plugins;
		Container = container;
	}

	public string Key => Descriptor.Key;

	public PluginDescriptor Descriptor { get; }

	/// <summary>The folder its code runs from (see <see cref="PluginShadowCopy"/>).</summary>
	public string Directory { get; }

	/// <summary>One assembly (= one plugin folder) may contain several <see cref="IPlugin"/> types.</summary>
	public IReadOnlyList<IPlugin> Plugins { get; }

	/// <summary>The plugin's own services; disposed when the plugin is unloaded.</summary>
	public IServiceProvider Services => Container;

	internal ServiceProvider Container { get; }

	/// <summary>Cancelled when the plugin is unloaded or the app shuts down.</summary>
	internal CancellationTokenSource Lifetime { get; } = new();

	internal List<Task> Running { get; } = [];

	internal bool IsStarted { get; set; }
}

/// <summary>
/// Loads and unloads plugins while the app runs, so installing, updating, enabling, disabling and removing a
/// plugin needs no restart. Every plugin gets its own service container (with <see cref="IPluginHost"/> and
/// <see cref="ISpeechService"/> from the host); unloading cancels its background services and disposes the
/// container. Its assembly stays in memory until the app exits (Avalonia keeps references to plugin types), but
/// nothing of it runs any more; enabling the same build again reuses it.
/// </summary>
public interface IPluginRuntime
{
	/// <summary>The plugins running now, in catalog order.</summary>
	IReadOnlyList<ActivePlugin> Active { get; }

	/// <summary>
	/// A plugin was loaded or unloaded. Raised on the thread that changed it (the UI thread in the app), before an
	/// unloaded plugin's services are disposed, so listeners let go of its engines, pages and blocks first.
	/// </summary>
	event EventHandler? Changed;

	bool IsActive(string key);

	/// <summary>Every <typeparamref name="T"/> the running plugins registered, in load order. Never throws.</summary>
	IReadOnlyList<T> GetServices<T>() where T : class;

	/// <summary>Loads an installed plugin if it isn't running. Never throws: a broken plugin is marked failed.</summary>
	Task<PluginLoadStatus> LoadAsync(string key);

	/// <summary>Stops a running plugin and disposes its services. Never throws.</summary>
	Task UnloadAsync(string key);

	/// <summary>Unloads the plugin if it runs, then loads the version installed now (after an update).</summary>
	Task<PluginLoadStatus> ReloadAsync(string key);

	/// <summary>Loads the enabled plugins that aren't running and unloads the disabled ones that are.</summary>
	Task ApplyAsync(Func<string, bool> isEnabled);
}

/// <summary>What loading a plugin folder gives: the folder its code runs from and its plugin instances.</summary>
internal sealed record PluginBuild(string Directory, IReadOnlyList<IPlugin> Plugins);

internal sealed class PluginRuntime : IPluginRuntime, IDisposable
{
	// Background services get this long to stop before the plugin's services are disposed anyway
	internal static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

	private readonly PluginCatalog _catalog;
	private readonly IPluginHost _host;
	private readonly ISpeechService _speech;
	private readonly string _databasePath;
	private readonly ISettingsStorage? _storage;
	private readonly Func<PluginDescriptor, PluginBuild> _load;
	private readonly bool _usesShadowCopies;
	// Loads, unloads and reconciliations run one at a time
	private readonly SemaphoreSlim _gate = new(1, 1);
	// Loaded assemblies by the folder they run from: enabling a build again doesn't load it twice
	private readonly Dictionary<string, Assembly> _assemblies = new(StringComparer.Ordinal);

	private ActivePlugin[] _active = [];
	private bool _disposed;

	public event EventHandler? Changed;

	public IReadOnlyList<ActivePlugin> Active => Volatile.Read(ref _active);

	/// <param name="speech">The host's voice, resolved on first use: it lists the plugins' engines, so it is created after them.</param>
	/// <param name="storage">When given, enabling and disabling plugins in Settings is applied as soon as it is saved.</param>
	/// <param name="load">Loads a plugin folder; tests pass their own. Default: from a shadow copy of the folder.</param>
	public PluginRuntime(PluginCatalog catalog, IPluginHost host, string databasePath, Func<ISpeechService?>? speech = null,
		ISettingsStorage? storage = null, Func<PluginDescriptor, PluginBuild>? load = null)
	{
		_catalog = catalog;
		_host = host;
		_databasePath = databasePath;
		_speech = new SpeechProxy(speech ?? (() => null));
		_usesShadowCopies = load is null;
		_load = load ?? LoadFromDisk;
		_storage = storage;

		if (_storage is not null)
			_storage.SettingsSaved += OnSettingsSaved;
	}

	public bool IsActive(string key) => Find(key) is not null;

	public IReadOnlyList<T> GetServices<T>() where T : class
	{
		var active = Volatile.Read(ref _active);
		if (active.Length == 0)
			return [];

		var result = new List<T>();
		foreach (var plugin in active)
		{
			try
			{
				result.AddRange(plugin.Container.GetServices<T>());
			}
			catch (Exception ex)
			{
				// Unloaded meanwhile (disposed), or a constructor that throws: only this plugin's services are missing
				Trace.WriteLine($"{plugin.Key}: {typeof(T).Name} could not be created: {ex}");
			}
		}

		return result;
	}

	/// <summary>
	/// Startup: loads every enabled plugin, before the main window, so its pages are in the sidebar from the start.
	/// Their background services start with <see cref="StartBackgroundServices"/>. Never throws.
	/// </summary>
	public void LoadEnabled(Func<string, bool> isEnabled)
	{
		var loaded = new List<ActivePlugin>();
		foreach (var plugin in _catalog.Installed.ToList())
		{
			var key = plugin.Descriptor.Key;
			if (plugin.IsRemovalPending || !isEnabled(key))
			{
				_catalog.SetStatus(key, PluginLoadStatus.Disabled);
				continue;
			}

			try
			{
				loaded.Add(Build(plugin.Descriptor));
				_catalog.SetStatus(key, PluginLoadStatus.Loaded);
			}
			catch (Exception ex)
			{
				MarkFailed(key, ex);
			}
		}

		Volatile.Write(ref _active, loaded.ToArray());
		// Anything created before this (and listening) picks the plugins up too
		if (loaded.Count > 0)
			RaiseChanged();

		// Copies of builds that are no longer installed or enabled: nothing holds them at this point
		if (_usesShadowCopies)
			PluginShadowCopy.Cleanup(_catalog.Root, [.. loaded.Select(a => a.Directory)]);
	}

	/// <summary>
	/// Startup: starts the background services of the plugins loaded by <see cref="LoadEnabled"/>, after the
	/// host's database migration. A plugin whose services can't be created is unloaded. Never throws.
	/// </summary>
	public void StartBackgroundServices()
	{
		foreach (var active in Active)
		{
			try
			{
				Start(active);
			}
			catch (Exception ex)
			{
				MarkFailed(active.Key, ex);
				Remove(active);
				_ = StopAsync(active);
			}
		}
	}

	public async Task<PluginLoadStatus> LoadAsync(string key)
	{
		await _gate.WaitAsync();
		try
		{
			return await LoadCoreAsync(key);
		}
		finally
		{
			_gate.Release();
		}
	}

	public async Task UnloadAsync(string key)
	{
		await _gate.WaitAsync();
		try
		{
			await UnloadCoreAsync(key);
		}
		finally
		{
			_gate.Release();
		}
	}

	public async Task<PluginLoadStatus> ReloadAsync(string key)
	{
		await _gate.WaitAsync();
		try
		{
			await UnloadCoreAsync(key);
			return await LoadCoreAsync(key);
		}
		finally
		{
			_gate.Release();
		}
	}

	public async Task ApplyAsync(Func<string, bool> isEnabled)
	{
		await _gate.WaitAsync();
		try
		{
			foreach (var plugin in _catalog.Installed.ToList())
			{
				var key = plugin.Descriptor.Key;
				var enabled = !plugin.IsRemovalPending && isEnabled(key);

				if (enabled)
				{
					// A plugin that failed stays failed until it is turned off and on again (or updated)
					if (!IsActive(key) && plugin.Status != PluginLoadStatus.Failed)
						await LoadCoreAsync(key);
				}
				else if (IsActive(key))
				{
					await UnloadCoreAsync(key);
				}
				else if (plugin.Status == PluginLoadStatus.Failed)
				{
					_catalog.SetStatus(key, PluginLoadStatus.Disabled);
				}
			}
		}
		finally
		{
			_gate.Release();
		}
	}

	/// <summary>App shutdown, first step: tells every background service to stop.</summary>
	public void Stop()
	{
		foreach (var active in Active)
			Cancel(active);
	}

	public void Dispose()
	{
		if (_disposed)
			return;

		_disposed = true;
		if (_storage is not null)
			_storage.SettingsSaved -= OnSettingsSaved;

		var active = Interlocked.Exchange(ref _active, Array.Empty<ActivePlugin>());
		foreach (var plugin in active)
		{
			Cancel(plugin);
			try
			{
				plugin.Container.Dispose();
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"{plugin.Key}: disposing its services failed: {ex}");
			}
		}
	}

	private async Task<PluginLoadStatus> LoadCoreAsync(string key)
	{
		if (_disposed)
			return PluginLoadStatus.Disabled;

		if (IsActive(key))
			return PluginLoadStatus.Loaded;

		if (_catalog.Find(key) is not { IsRemovalPending: false } plugin)
			return PluginLoadStatus.Disabled;

		ActivePlugin active;
		try
		{
			// Off the UI thread: copying the folder, loading the assembly and ConfigureServices
			active = await Task.Run(() => Build(plugin.Descriptor));
		}
		catch (Exception ex)
		{
			MarkFailed(key, ex);
			return PluginLoadStatus.Failed;
		}

		// The app closed while it was loading
		if (_disposed)
		{
			await StopAsync(active);
			return PluginLoadStatus.Disabled;
		}

		try
		{
			Start(active);
		}
		catch (Exception ex)
		{
			MarkFailed(key, ex);
			await StopAsync(active);
			return PluginLoadStatus.Failed;
		}

		Volatile.Write(ref _active, Volatile.Read(ref _active).Append(active).ToArray());
		_catalog.SetStatus(key, PluginLoadStatus.Loaded);
		RaiseChanged();
		return PluginLoadStatus.Loaded;
	}

	private async Task UnloadCoreAsync(string key)
	{
		if (Find(key) is not { } active)
			return;

		Remove(active);
		_catalog.SetStatus(key, PluginLoadStatus.Disabled);
		await StopAsync(active);
	}

	/// <summary>Takes the plugin out of <see cref="Active"/> and tells the listeners, while its services still work.</summary>
	private void Remove(ActivePlugin active)
	{
		Volatile.Write(ref _active, Volatile.Read(ref _active).Where(a => !ReferenceEquals(a, active)).ToArray());
		RaiseChanged();
	}

	private ActivePlugin Build(PluginDescriptor descriptor)
	{
		var build = _load(descriptor);
		if (build.Plugins.Count == 0)
			throw new InvalidOperationException("No IPlugin implementation found.");

		var services = new ServiceCollection();
		// Host services first, so a plugin may replace them in its own container. Instances: never disposed here.
		services.AddSingleton(_host);
		services.AddSingleton(_speech);

		// A plugin that throws halfway through leaves nothing behind: the collection is dropped
		foreach (var plugin in build.Plugins)
		{
			var dataDirectory = System.IO.Directory.CreateDirectory(
				IOPath.Combine(_catalog.Root, "_data", plugin.Id)).FullName;
			plugin.ConfigureServices(services, new PluginContext(build.Directory, dataDirectory, _databasePath));
		}

		return new ActivePlugin(descriptor, build.Directory, build.Plugins, services.BuildServiceProvider());
	}

	private static void Start(ActivePlugin active)
	{
		if (active.IsStarted)
			return;

		active.IsStarted = true;
		var services = active.Container.GetServices<IPluginBackgroundService>().ToList();
		foreach (var service in services)
			active.Running.Add(RunAsync(service, active.Lifetime.Token));
	}

	private static async Task RunAsync(IPluginBackgroundService service, CancellationToken cancellationToken)
	{
		try
		{
			// Task.Run: a plugin doing synchronous work before its first await must not block the UI
			await Task.Run(() => service.StartAsync(cancellationToken), cancellationToken);
		}
		catch (OperationCanceledException)
		{
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Plugin service {service.GetType().FullName} failed: {ex}");
		}
	}

	/// <summary>Cancels the background services, waits for them (bounded), then disposes the plugin's services.</summary>
	private static async Task StopAsync(ActivePlugin active)
	{
		Cancel(active);

		if (active.Running.Count > 0)
		{
			try
			{
				await Task.WhenAll(active.Running).WaitAsync(StopTimeout);
			}
			catch (TimeoutException)
			{
				Trace.WriteLine($"{active.Key}: background services didn't stop within {StopTimeout.TotalSeconds:0} s.");
			}
		}

		try
		{
			await active.Container.DisposeAsync();
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"{active.Key}: disposing its services failed: {ex}");
		}

		active.Lifetime.Dispose();
	}

	private static void Cancel(ActivePlugin active)
	{
		try
		{
			active.Lifetime.Cancel();
		}
		catch (ObjectDisposedException)
		{
		}
		catch (AggregateException ex)
		{
			// A cancellation callback of the plugin threw
			Trace.WriteLine($"{active.Key}: stopping failed: {ex}");
		}
	}

	private PluginBuild LoadFromDisk(PluginDescriptor descriptor)
	{
		var directory = PluginShadowCopy.Prepare(_catalog.Root, descriptor);

		Assembly assembly;
		lock (_assemblies)
		{
			if (!_assemblies.TryGetValue(directory, out assembly!))
			{
				assembly = PluginLoader.LoadAssembly(IOPath.Combine(directory, descriptor.Key + ".dll"));
				_assemblies[directory] = assembly;
			}
		}

		return new PluginBuild(directory, PluginLoader.CreatePlugins(assembly));
	}

	private ActivePlugin? Find(string key) => Volatile.Read(ref _active)
		.FirstOrDefault(a => string.Equals(a.Key, key, StringComparison.OrdinalIgnoreCase));

	private void MarkFailed(string key, Exception ex)
	{
		Trace.WriteLine($"Plugin '{key}' failed to load: {ex}");
		_catalog.SetStatus(key, PluginLoadStatus.Failed, ex is TargetInvocationException { InnerException: { } inner }
			? inner.Message
			: ex.Message);
	}

	private void RaiseChanged()
	{
		if (Changed is not { } handlers)
			return;

		// One failing listener must not keep the others holding an unloaded plugin
		foreach (var handler in handlers.GetInvocationList().Cast<EventHandler>())
		{
			try
			{
				handler(this, EventArgs.Empty);
			}
			catch (Exception ex)
			{
				Trace.WriteLine($"Plugin runtime listener failed: {ex}");
			}
		}
	}

	private void OnSettingsSaved(AppSettings settings) => _ = ApplySavedAsync(settings);

	private async Task ApplySavedAsync(AppSettings settings)
	{
		try
		{
			await ApplyAsync(settings.IsAddonEnabled);
		}
		catch (Exception ex)
		{
			Trace.WriteLine($"Applying plugin settings failed: {ex}");
		}
	}

	/// <summary>The host's voice in plugin containers. Not owned by them, so never disposed with a plugin.</summary>
	private sealed class SpeechProxy(Func<ISpeechService?> resolve) : ISpeechService
	{
		private ISpeechService? _target;

		private ISpeechService? Target => _target ??= resolve();

		public bool IsEnabled => Target?.IsEnabled == true;

		public void Say(string text, SpeechPriority priority = SpeechPriority.Normal) => Target?.Say(text, priority);

		public void StopAll() => Target?.StopAll();
	}
}
