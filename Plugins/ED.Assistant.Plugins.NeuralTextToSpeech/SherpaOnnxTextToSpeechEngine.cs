using ED.Assistant.Plugins.NeuralTextToSpeech.Audio;
using ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;
using ED.Assistant.Plugins.NeuralTextToSpeech.Voices;

namespace ED.Assistant.Plugins.NeuralTextToSpeech;

/// <summary>
/// Neural voices (Piper / VITS and Kokoro models) run locally by sherpa-onnx and played through PortAudio.
/// <list type="bullet">
/// <item>Nothing native is loaded until the first announcement; then only the chosen voice's model.</item>
/// <item>Speech starts after the first sentence is generated, while the rest is still being generated.</item>
/// <item>Repeated announcements replay from <see cref="AudioCache"/> without any inference.</item>
/// <item>Inference uses at most two threads (<see cref="SpeechTuning.Threads"/>), so the game keeps its CPU.</item>
/// <item>The text is first rewritten into words of the model's lexicon (<see cref="SpokenText"/>): sherpa-onnx
/// skips unknown words silently, which muted procedural system and body names and numbers.</item>
/// </list>
/// </summary>
internal sealed class SherpaOnnxTextToSpeechEngine : ITextToSpeechEngine, IDisposable
{
    public const string EngineId = "sherpa-onnx";

    private readonly VoiceCatalog _catalog;
    private readonly Lazy<ISpeechSynthesizer> _synthesizer;
    private readonly Lazy<IAudioPlayer> _player;
    private readonly AudioCache _cache;
    private readonly bool _platformSupported;
    private readonly Lock _lexiconLock = new();
    private (IReadOnlyList<string> Paths, Lexicon Words)? _lexicon;
    private int _disposed;

    public SherpaOnnxTextToSpeechEngine(VoiceCatalog catalog)
        : this(catalog, () => new SherpaOnnxSynthesizer(), () => new PortAudioPlayer(), new AudioCache(),
            SpeechTuning.IsCurrentPlatformSupported())
    {
    }

    internal SherpaOnnxTextToSpeechEngine(VoiceCatalog catalog, Func<ISpeechSynthesizer> synthesizer,
        Func<IAudioPlayer> player, AudioCache cache, bool platformSupported)
    {
        _catalog = catalog;
        _synthesizer = new Lazy<ISpeechSynthesizer>(synthesizer, LazyThreadSafetyMode.ExecutionAndPublication);
        _player = new Lazy<IAudioPlayer>(player, LazyThreadSafetyMode.ExecutionAndPublication);
        _cache = cache;
        _platformSupported = platformSupported;
    }

    public string Id => EngineId;
    public string Name => "Neural voices (sherpa-onnx)";

    /// <summary>Listed in Settings → Voice wherever the native libraries run, voice models or not.</summary>
    public bool IsAvailable => _platformSupported;

    /// <summary>
    /// At least one usable voice model: until then the host never picks this engine on its own.
    /// A file-name check, cached for seconds.
    /// </summary>
    public bool IsReady => _platformSupported && _catalog.GetSnapshot().HasUsableVoices;

    /// <summary>Throws with setup instructions when no voice model is installed: Settings → Voice shows the message.</summary>
    public Task<IReadOnlyList<SpeechVoice>> GetVoicesAsync(CancellationToken cancellationToken = default)
        => Task.Run(() =>
        {
            var snapshot = _catalog.GetSnapshot(refresh: true);
            return snapshot.HasUsableVoices ? snapshot.Voices() : throw new InvalidOperationException(NoVoicesMessage);
        }, cancellationToken);

    internal string NoVoicesMessage =>
        "no voice model installed yet. Add one in Settings → Plugins → Neural Text-to-Speech (gear button), " +
        $"or extract a Piper or Kokoro model into {_catalog.Root}.";

    // Off the caller's thread: Settings → Test calls this from the UI thread, and opening the
    // audio device or loading a model blocks
    public Task SpeakAsync(string text, SpeechOptions options, CancellationToken cancellationToken = default)
        => Task.Run(() => SpeakCoreAsync(text, options, cancellationToken), cancellationToken);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        if (_synthesizer.IsValueCreated)
            _synthesizer.Value.Dispose();

        if (_player.IsValueCreated)
            _player.Value.Dispose();

        _cache.Clear();
        lock (_lexiconLock)
            _lexicon = null;
    }

    /// <summary>
    /// The words of <paramref name="model"/>'s lexicon: read once when the model is first used (on the
    /// synthesis thread), kept while the voice uses the same lexicon files.
    /// </summary>
    internal Lexicon LexiconOf(VoiceModel model)
    {
        lock (_lexiconLock)
        {
            if (_lexicon is { } loaded && loaded.Paths.SequenceEqual(model.Lexicons, StringComparer.Ordinal))
                return loaded.Words;

            var words = Lexicon.Load(model.Lexicons);
            _lexicon = (model.Lexicons, words);
            return words;
        }
    }

    /// <summary>The model and speaker for <paramref name="voiceId"/>, falling back to the default voice.</summary>
    internal (VoiceModel Model, int Speaker) Resolve(string? voiceId)
    {
        var snapshot = _catalog.GetSnapshot();
        if (snapshot.TryFind(voiceId, out var model, out var speaker))
            return (model, speaker);

        // Added in the last few seconds?
        if (voiceId is not null)
        {
            snapshot = _catalog.GetSnapshot(refresh: true);
            if (snapshot.TryFind(voiceId, out model, out speaker))
                return (model, speaker);
        }

        // "System default", or the saved voice was deleted: speak rather than stay silent
        return snapshot.Default is { } fallback
            ? (fallback, 0)
            : throw new InvalidOperationException(char.ToUpperInvariant(NoVoicesMessage[0]) + NoVoicesMessage[1..]);
    }

    private async Task SpeakCoreAsync(string text, SpeechOptions options, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text))
            return;

        options = options.Normalize();
        var gain = SpeechTuning.Gain(options.Volume);
        if (gain <= 0f)
            return; // muted: nothing to generate

        var (model, speaker) = Resolve(options.VoiceId);
        var key = new AudioCacheKey(VoiceRef.Format(model.Key, speaker, model.SpeakerCount), options.Rate, text);

        if (_cache.TryGet(key, out var cached))
        {
            await PlayAsync(cached, gain, cancellationToken).ConfigureAwait(false);
            return;
        }

        var synthesizer = _synthesizer.Value;
        // The first utterance with a voice loads its model (about a second); later ones reuse it
        var sampleRate = await RunBlocking(() => synthesizer.Load(model))
            .WaitAsync(cancellationToken).ConfigureAwait(false);

        using var playback = _player.Value.Start(sampleRate, gain);
        var speed = SpeechTuning.Speed(options.Rate);

        _ = RunBlocking(() =>
        {
            try
            {
                var spoken = SpokenText.Normalize(text, LexiconOf(model));
                var audio = synthesizer.Synthesize(model, speaker, speed, spoken, chunk =>
                {
                    if (cancellationToken.IsCancellationRequested)
                        return false;

                    playback.Write(chunk);
                    return true;
                });

                // Only complete speech is worth replaying
                if (!cancellationToken.IsCancellationRequested)
                    _cache.Add(key, audio);

                playback.Complete();
            }
            catch (Exception ex)
            {
                playback.Fail(ex);
            }

            return true;
        });

        await WaitAsync(playback, cancellationToken).ConfigureAwait(false);
    }

    private async Task PlayAsync(SpeechAudio audio, float gain, CancellationToken cancellationToken)
    {
        using var playback = _player.Value.Start(audio.SampleRate, gain);
        playback.Write(audio.Samples);
        playback.Complete();
        await WaitAsync(playback, cancellationToken).ConfigureAwait(false);
    }

    private static async Task WaitAsync(IAudioPlayback playback, CancellationToken cancellationToken)
    {
        try
        {
            await playback.Completion.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Silence at once; a sentence still being generated is dropped by its callback
            playback.Stop();
            throw;
        }
    }

    // Native inference blocks for a while: a dedicated thread, not a thread-pool one
    private static Task<T> RunBlocking<T>(Func<T> work)
        => Task.Factory.StartNew(work, CancellationToken.None,
            TaskCreationOptions.LongRunning | TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
}
