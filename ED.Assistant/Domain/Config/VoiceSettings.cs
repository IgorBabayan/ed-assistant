using ED.Assistant.Plugins;

namespace ED.Assistant.Domain.Config;

/// <summary>Settings → Voice. Speech needs a text-to-speech plugin; without one these are kept but unused.</summary>
public sealed class VoiceSettings
{
	[JsonPropertyName(nameof(Enabled))]
	public bool Enabled { get; set; } = true;

	/// <summary><see cref="ITextToSpeechEngine.Id"/>, or null for the first available engine.</summary>
	[JsonPropertyName(nameof(EngineId))]
	public string? EngineId { get; set; }

	/// <summary><see cref="SpeechVoice.Id"/>, or null for the engine's default voice.</summary>
	[JsonPropertyName(nameof(VoiceId))]
	public string? VoiceId { get; set; }

	[JsonPropertyName(nameof(Rate))]
	public int Rate { get; set; }

	[JsonPropertyName(nameof(Volume))]
	public int Volume { get; set; } = SpeechOptions.MaxVolume;

	public SpeechOptions ToOptions() => new SpeechOptions(VoiceId, Rate, Volume).Normalize();
}
