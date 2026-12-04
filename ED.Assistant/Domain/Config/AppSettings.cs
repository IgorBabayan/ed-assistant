namespace ED.Assistant.Domain.Config;

public class AppSettings
{
	public const int DefaultReadLogsForDays = 5;
	
	[JsonPropertyName(nameof(LogFolder))]
	public string? LogFolder { get; set; }

	[JsonPropertyName(nameof(IsAutoWatchEnable))]
	public bool IsAutoWatchEnable { get; set; }

	[JsonPropertyName(nameof(HideExcludedSignals))]
	public bool HideExcludedSignals { get; set; }

	/// <summary>Exobiology: hides the "Predicted (partial)" species, the ones the body only possibly matches.</summary>
	[JsonPropertyName(nameof(HidePartialPredictions))]
	public bool HidePartialPredictions { get; set; }
	
	[JsonPropertyName(nameof(ReadLogsForDays))]
	public int ReadLogsForDays { get; set; } = DefaultReadLogsForDays;
	
	[JsonPropertyName(nameof(Addons))]
	public Dictionary<string, bool> Addons { get; set; } = new();
	
	[JsonPropertyName(nameof(AutoUpdate))]
	public bool AutoUpdate { get; set; }

	/// <summary>
	/// Installed plugins update themselves in the background after startup and take effect on the next start.
	/// On by default (also for settings saved before it existed).
	/// </summary>
	[JsonPropertyName(nameof(AutoUpdatePlugins))]
	public bool AutoUpdatePlugins { get; set; } = true;

	[JsonPropertyName(nameof(Voice))]
	public VoiceSettings Voice { get; set; } = new();

	/// <summary>Global hotkeys: <see cref="ED.Assistant.Domain.Hotkeys.HotkeyAction"/> name → "Ctrl+Shift+O". None by default.</summary>
	[JsonPropertyName(nameof(Hotkeys))]
	public Dictionary<string, string> Hotkeys { get; set; } = new();

	public bool IsAddonEnabled(string key) => !Addons.TryGetValue(key, out var enabled) || enabled;
}
