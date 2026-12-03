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

	/// <summary>Exobiology: hides the species predicted from the body's scan (not sampled yet).</summary>
	[JsonPropertyName(nameof(HidePredictedSignals))]
	public bool HidePredictedSignals { get; set; }
	
	[JsonPropertyName(nameof(ReadLogsForDays))]
	public int ReadLogsForDays { get; set; } = DefaultReadLogsForDays;
	
	[JsonPropertyName(nameof(Addons))]
	public Dictionary<string, bool> Addons { get; set; } = new();
	
	[JsonPropertyName(nameof(AutoUpdate))]
	public bool AutoUpdate { get; set; }

	[JsonPropertyName(nameof(Voice))]
	public VoiceSettings Voice { get; set; } = new();

	public bool IsAddonEnabled(string key) => !Addons.TryGetValue(key, out var enabled) || enabled;
}
