namespace ED.Assistant.Plugins;

/// <summary>A voice an engine can speak with.</summary>
/// <param name="Id">Engine-specific identifier, stored in settings and passed back in <see cref="SpeechOptions.VoiceId"/>.</param>
/// <param name="Name">Shown in Settings → Voice.</param>
/// <param name="Culture">BCP-47 culture ("en-US") when the engine reports one.</param>
public sealed record SpeechVoice(string Id, string Name, string? Culture = null)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Culture) ? Name : $"{Name} ({Culture})";
}

/// <summary>How to speak one utterance. Engines map the normalized ranges onto their own scales.</summary>
/// <param name="VoiceId">One of the engine's <see cref="SpeechVoice.Id"/>, or null for the system default.</param>
/// <param name="Rate">-10 (slowest) … 0 (normal) … 10 (fastest).</param>
/// <param name="Volume">0 (silent) … 100 (full).</param>
public sealed record SpeechOptions(string? VoiceId = null, int Rate = 0, int Volume = 100)
{
    public const int MinRate = -10;
    public const int MaxRate = 10;
    public const int MinVolume = 0;
    public const int MaxVolume = 100;

    public static SpeechOptions Default { get; } = new();

    /// <summary>The same options with <see cref="Rate"/> and <see cref="Volume"/> clamped to their ranges.</summary>
    public SpeechOptions Normalize() => this with
    {
        Rate = Math.Clamp(Rate, MinRate, MaxRate),
        Volume = Math.Clamp(Volume, MinVolume, MaxVolume)
    };
}

/// <summary>
/// A text-to-speech engine. Plugins register implementations in <see cref="IPlugin.ConfigureServices"/>
/// (<c>services.AddSingleton&lt;ITextToSpeechEngine, MyEngine&gt;()</c>); several may be installed at once,
/// the user picks one in Settings → Voice. The host queues utterances and calls <see cref="SpeakAsync"/>
/// one at a time, never concurrently.
/// </summary>
public interface ITextToSpeechEngine
{
    /// <summary>Stable identifier, stored in settings ("windows-sapi").</summary>
    string Id { get; }

    /// <summary>Shown in Settings → Voice.</summary>
    string Name { get; }

    /// <summary>Whether the engine can speak on this machine. Must be cheap: cache the check.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Whether the engine can speak right now without more setup (e.g. it needs a voice model and has one).
    /// An available engine that isn't ready is still listed in Settings → Voice, so the user can find and set
    /// it up, but the host never falls back to it when no engine was chosen. Must be cheap. Default: true,
    /// a default member, so engines built against an older Abstractions still load.
    /// </summary>
    bool IsReady => true;

    /// <summary>Voices installed on this machine. Called off the UI thread; may be slow the first time.</summary>
    Task<IReadOnlyList<SpeechVoice>> GetVoicesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Speaks <paramref name="text"/> and completes when it has been spoken.
    /// Cancelling must stop the speech at once and end with <see cref="OperationCanceledException"/>.
    /// </summary>
    Task SpeakAsync(string text, SpeechOptions options, CancellationToken cancellationToken = default);
}

public enum SpeechPriority
{
    /// <summary>Dropped first when the queue is full.</summary>
    Low,
    Normal,
    /// <summary>Interrupts anything less important and is spoken next.</summary>
    High
}

/// <summary>
/// The host's voice: queues announcements and speaks them with the engine chosen in Settings → Voice.
/// Plugins can take it from DI to announce their own events.
/// </summary>
public interface ISpeechService
{
    /// <summary>Voice is turned on in settings and an engine is available.</summary>
    bool IsEnabled { get; }

    /// <summary>Queues <paramref name="text"/>. Returns at once, never throws; ignored while voice is off.</summary>
    void Say(string text, SpeechPriority priority = SpeechPriority.Normal);

    /// <summary>Stops the current utterance and clears the queue.</summary>
    void StopAll();
}
