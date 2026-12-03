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

	/// <summary>
	/// Reworded announcements by <see cref="VoiceTemplate.Key"/>; only the ones that differ from the default
	/// are stored. An empty text silences that announcement.
	/// </summary>
	[JsonPropertyName(nameof(Templates))]
	public Dictionary<string, string>? Templates { get; set; }

	/// <summary>
	/// <see cref="VoiceTemplate.Key"/> of the announcements turned off in Settings → Voice; their wording is kept.
	/// Null when none is muted.
	/// </summary>
	[JsonPropertyName(nameof(MutedAnnouncements))]
	public List<string>? MutedAnnouncements { get; set; }

		public SpeechOptions ToOptions() => new SpeechOptions(VoiceId, Rate, Volume).Normalize();
}
