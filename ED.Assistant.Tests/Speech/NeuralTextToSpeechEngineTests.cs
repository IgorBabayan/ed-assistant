using System.Collections.Concurrent;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.NeuralTextToSpeech;
using ED.Assistant.Plugins.NeuralTextToSpeech.Audio;
using ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;
using ED.Assistant.Plugins.NeuralTextToSpeech.Voices;

namespace ED.Assistant.Tests.Speech;

public sealed class NeuralTextToSpeechEngineTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly string _root = Directory.CreateTempSubdirectory("ed-neural-").FullName;
    private readonly FakeSynthesizer _synthesizer = new();
    private readonly FakePlayer _player = new();
    private int _synthesizersCreated;
    private int _playersCreated;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public async Task Speak_PlaysEverySentenceAsItIsGenerated()
    {
        AddVoice("amy");
        _synthesizer.Chunks = [[0.1f, 0.2f], [0.3f]];
        using var engine = CreateEngine();

        await engine.SpeakAsync("Hello. Commander.", new SpeechOptions(Volume: 50)).WaitAsync(Timeout);

        var playback = Assert.Single(_player.Started);
        Assert.Equal(22050, playback.SampleRate);
        Assert.Equal(0.5f, playback.Gain);
        Assert.Equal(new[] { 0.1f, 0.2f, 0.3f }, playback.Written);
        Assert.True(playback.Completed);
        Assert.Equal(("amy", 0, 1f, "Hello. Commander."), Assert.Single(_synthesizer.Requests));
    }

    [Fact]
    public async Task Speak_Repeated_ReplaysFromTheCacheWithoutInference()
    {
        AddVoice("amy");
        _synthesizer.Chunks = [[0.5f, 0.25f]];
        using var engine = CreateEngine();

        await engine.SpeakAsync("Fuel scooping complete", SpeechOptions.Default).WaitAsync(Timeout);
        await engine.SpeakAsync("Fuel scooping complete", new SpeechOptions(Volume: 20)).WaitAsync(Timeout);

        Assert.Single(_synthesizer.Requests);
        Assert.Equal(2, _player.Started.Count);
        Assert.Equal(new[] { 0.5f, 0.25f }, _player.Started[1].Written);
        Assert.Equal(0.2f, _player.Started[1].Gain, 4); // volume applies to cached speech too
    }

    [Fact]
    public async Task Speak_AnotherSpeed_IsSynthesizedAgain()
    {
        AddVoice("amy");
        using var engine = CreateEngine();

        await engine.SpeakAsync("Jump complete", SpeechOptions.Default).WaitAsync(Timeout);
        await engine.SpeakAsync("Jump complete", new SpeechOptions(Rate: 10)).WaitAsync(Timeout);

        Assert.Equal(new[] { 1f, 2f }, _synthesizer.Requests.Select(r => r.Speed));
    }

    [Fact]
    public async Task Speak_Muted_DoesNothing()
    {
        AddVoice("amy");
        using var engine = CreateEngine();

        await engine.SpeakAsync("Hello", new SpeechOptions(Volume: 0)).WaitAsync(Timeout);

        Assert.Empty(_player.Started);
        Assert.Empty(_synthesizer.Requests);
    }

    [Fact]
    public async Task Speak_Cancelled_SilencesAtOnce_AndKeepsNothing()
    {
        AddVoice("amy");
        _synthesizer.Chunks = [[0.1f], [0.2f]];
        _synthesizer.PauseAfterFirstChunk = true;
        using var engine = CreateEngine();
        using var cancellation = new CancellationTokenSource();

        var speaking = engine.SpeakAsync("A long sentence. And another.", SpeechOptions.Default, cancellation.Token);
        await _synthesizer.FirstChunkSent.WaitAsync(Timeout);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => speaking.WaitAsync(Timeout));
        _synthesizer.Resume();
        await _synthesizer.Finished.WaitAsync(Timeout);

        var playback = Assert.Single(_player.Started);
        Assert.True(playback.Stopped);
        Assert.Equal(new[] { 0.1f }, playback.Written); // the second sentence was never played
        Assert.True(_synthesizer.StoppedEarly);

        // Not cached: saying it again synthesizes again
        _synthesizer.PauseAfterFirstChunk = false;
        await engine.SpeakAsync("A long sentence. And another.", SpeechOptions.Default).WaitAsync(Timeout);
        Assert.Equal(2, _synthesizer.Requests.Count);
    }

    [Fact]
    public async Task Speak_AlreadyCancelled_Throws()
    {
        AddVoice("amy");
        using var engine = CreateEngine();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => engine.SpeakAsync("Hello", SpeechOptions.Default, new CancellationToken(true)));
        Assert.Empty(_player.Started);
    }

    [Fact]
    public async Task Speak_SynthesisFailure_IsReported()
    {
        AddVoice("amy");
        _synthesizer.Failure = new InvalidOperationException("model broken");
        using var engine = CreateEngine();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => engine.SpeakAsync("Hello", SpeechOptions.Default).WaitAsync(Timeout));

        Assert.Equal("model broken", error.Message);

        // Nothing was cached: the next attempt tries again
        _synthesizer.Failure = null;
        await engine.SpeakAsync("Hello", SpeechOptions.Default).WaitAsync(Timeout);
        Assert.Equal(2, _synthesizer.Requests.Count);
    }

    [Fact]
    public async Task Speak_ChosenSpeaker_IsPassedToTheModel()
    {
        AddVoice("amy");
        AddVoice("kokoro", speakers: 3);
        using var engine = CreateEngine();

        await engine.SpeakAsync("Hello", new SpeechOptions(VoiceId: "kokoro#2")).WaitAsync(Timeout);

        Assert.Equal(("kokoro", 2), (_synthesizer.Requests[0].Model, _synthesizer.Requests[0].Speaker));
    }

    [Fact]
    public async Task Speak_UnknownOrDefaultVoice_UsesTheFirstModel()
    {
        AddVoice("amy");
        AddVoice("bob");
        using var engine = CreateEngine();

        await engine.SpeakAsync("One", new SpeechOptions(VoiceId: "uninstalled")).WaitAsync(Timeout);
        await engine.SpeakAsync("Two", SpeechOptions.Default).WaitAsync(Timeout);

        Assert.Equal(new[] { "amy", "amy" }, _synthesizer.Requests.Select(r => r.Model));
    }

    [Fact]
    public async Task Speak_VoiceAddedJustNow_IsFound()
    {
        AddVoice("amy");
        using var engine = CreateEngine();
        Assert.True(engine.IsReady); // the catalog is now cached

        AddVoice("bob");
        await engine.SpeakAsync("Hello", new SpeechOptions(VoiceId: "bob")).WaitAsync(Timeout);

        Assert.Equal("bob", _synthesizer.Requests[0].Model);
    }

    [Fact]
    public async Task Speak_WithoutVoices_SaysWhereToPutThem()
    {
        using var engine = CreateEngine();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => engine.SpeakAsync("Hello", SpeechOptions.Default).WaitAsync(Timeout));

        Assert.Contains(_root, error.Message);
    }

    [Fact]
    public void IsAvailable_OnSupportedPlatforms_EvenWithoutVoices_SoSettingsListsIt()
    {
        using (var engine = CreateEngine())
            Assert.True(engine.IsAvailable);

        using (var engine = CreateEngine(platformSupported: false))
            Assert.False(engine.IsAvailable);
    }

    [Fact]
    public void IsReady_NeedsAUsableVoice()
    {
        ITextToSpeechEngine engine = CreateEngine();
        Assert.False(engine.IsReady); // through the interface, as the host asks

        AddVoice("amy");
        using (var withVoice = CreateEngine())
            Assert.True(((ITextToSpeechEngine)withVoice).IsReady);

        using (var unsupported = CreateEngine(platformSupported: false))
            Assert.False(unsupported.IsReady);

        ((IDisposable)engine).Dispose();
    }

    [Fact]
    public async Task GetVoices_WithoutVoices_SaysHowToAddOne()
    {
        using var engine = CreateEngine();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.GetVoicesAsync().WaitAsync(Timeout));

        Assert.Contains("Settings → Plugins → Neural Text-to-Speech", error.Message);
        Assert.Contains(_root, error.Message);
    }

    [Fact]
    public async Task GetVoices_ListsEverySpeaker()
    {
        AddVoice("amy");
        AddVoice("kokoro", speakers: 2);
        using var engine = CreateEngine();

        var voices = await engine.GetVoicesAsync().WaitAsync(Timeout);

        Assert.Equal(new[] { "amy", "kokoro#0", "kokoro#1" }, voices.Select(v => v.Id));
    }

    [Fact]
    public async Task NativeParts_AreCreatedOnFirstSpeech_AndDisposedWithTheEngine()
    {
        AddVoice("amy");
        var engine = CreateEngine();

        Assert.True(engine.IsAvailable);
        await engine.GetVoicesAsync().WaitAsync(Timeout);
        Assert.Equal((0, 0), (_synthesizersCreated, _playersCreated));

        await engine.SpeakAsync("Hello", SpeechOptions.Default).WaitAsync(Timeout);
        Assert.Equal((1, 1), (_synthesizersCreated, _playersCreated));

        engine.Dispose();
        Assert.True(_synthesizer.Disposed);
        Assert.True(_player.Disposed);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => engine.SpeakAsync("Hello", SpeechOptions.Default));
    }

    [Fact]
    public async Task Speak_WordsMissingFromTheLexicon_AreRewritten_NotDropped()
    {
        // sherpa-onnx skips unknown words silently: "Byeia Aod FF-R d4-50" used to be said as nothing
        AddVoice("kokoro", lexicon: ["system", "body", "is", "ay", "oh", "dee", "ef", "are", "bee", "why", "e", "eye"]);
        using var engine = CreateEngine();

        await engine.SpeakAsync("System Byeia Aod FF-R d4-50. Body is 2.4", SpeechOptions.Default).WaitAsync(Timeout);

        Assert.Equal("System bee why e eye ay ay oh dee ef ef are dee four fifty. Body is two point four",
            Assert.Single(_synthesizer.Requests).Text);
    }

    [Fact]
    public async Task Speak_SystemCodeAndNumbers_NeverReachTheModelAsDigitsOrUnknownWords()
    {
        // Kokoro logged "OOV word skipped" for '0', '300', 'Fungoida'... and said only "P" of "ZF-P b19-2"
        AddVoice("kokoro", lexicon: ["system", "ay", "oh", "dee", "zee", "ef", "pee", "bee", "why", "e", "eye", "fun", "go", "ida"]);
        using var engine = CreateEngine();

        await engine.SpeakAsync("System Byeia Aod ZF-P b19-2. Fungoida 300, 0", SpeechOptions.Default).WaitAsync(Timeout);

        var spoken = Assert.Single(_synthesizer.Requests).Text;
        Assert.Equal("System bee why e eye ay ay oh dee zee ef pee bee nineteen two. Fun go ida three hundred, zero", spoken);
        Assert.DoesNotContain(spoken, char.IsAsciiDigit);
    }

    [Fact]
    public async Task Speak_LexiconIsReadOncePerVoice()
    {
        AddVoice("kokoro", lexicon: ["body"]);
        using var engine = CreateEngine();
        await engine.SpeakAsync("Body", SpeechOptions.Default).WaitAsync(Timeout);
        var first = engine.LexiconOf(engine.Resolve(null).Model);

        await engine.SpeakAsync("Body body", SpeechOptions.Default).WaitAsync(Timeout);

        Assert.Same(first, engine.LexiconOf(engine.Resolve(null).Model));
        Assert.Equal(1, first.Count);
    }

    [Fact]
    public void Engine_HasAStableId()
    {
        using var engine = CreateEngine();
        Assert.Equal("sherpa-onnx", engine.Id);
    }

    // ───────────── Helpers ─────────────

    private SherpaOnnxTextToSpeechEngine CreateEngine(bool platformSupported = true)
        => new(new VoiceCatalog(_root),
            () =>
            {
                Interlocked.Increment(ref _synthesizersCreated);
                return _synthesizer;
            },
            () =>
            {
                Interlocked.Increment(ref _playersCreated);
                return _player;
            },
            new AudioCache(),
            platformSupported);

    private void AddVoice(string name, int speakers = 1, string[]? lexicon = null)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        File.WriteAllText(Path.Combine(dir, "model.onnx"), "");
        File.WriteAllText(Path.Combine(dir, "tokens.txt"), "");
        File.WriteAllLines(Path.Combine(dir, "lexicon.txt"), (lexicon ?? []).Select(word => word + " x"));
        if (speakers > 1)
            File.WriteAllLines(Path.Combine(dir, "speakers.txt"), Enumerable.Range(0, speakers).Select(i => "s" + i));
    }

    private sealed class FakeSynthesizer : ISpeechSynthesizer
    {
        private readonly ManualResetEventSlim _resume = new(false);
        private readonly TaskCompletionSource _firstChunk = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public float[][] Chunks { get; set; } = [[0.1f]];
        public bool PauseAfterFirstChunk { get; set; }
        public Exception? Failure { get; set; }
        public bool StoppedEarly { get; private set; }
        public bool Disposed { get; private set; }

        public List<(string Model, int Speaker, float Speed, string Text)> Requests { get; } = [];

        public Task FirstChunkSent => _firstChunk.Task;
        public Task Finished => _finished.Task;

        public void Resume() => _resume.Set();

        public int Load(VoiceModel model) => 22050;

        public SpeechAudio Synthesize(VoiceModel model, int speaker, float speed, string text, Func<float[], bool> onChunk)
        {
            try
            {
                lock (Requests)
                    Requests.Add((model.Key, speaker, speed, text));

                if (Failure is not null)
                    throw Failure;

                var all = new List<float>();
                for (var i = 0; i < Chunks.Length; i++)
                {
                    all.AddRange(Chunks[i]);
                    if (!onChunk(Chunks[i]))
                    {
                        StoppedEarly = true;
                        break;
                    }

                    if (i == 0)
                    {
                        _firstChunk.TrySetResult();
                        if (PauseAfterFirstChunk)
                            _resume.Wait(Timeout);
                    }
                }

                return new SpeechAudio([.. all], 22050);
            }
            finally
            {
                _finished.TrySetResult();
            }
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class FakePlayer : IAudioPlayer
    {
        public List<FakePlayback> Started { get; } = [];
        public bool Disposed { get; private set; }

        public IAudioPlayback Start(int sampleRate, float gain)
        {
            var playback = new FakePlayback(sampleRate, gain);
            lock (Started)
                Started.Add(playback);
            return playback;
        }

        public void Dispose() => Disposed = true;
    }

    /// <summary>Plays instantly: <see cref="Completion"/> ends as soon as everything was written.</summary>
    private sealed class FakePlayback(int sampleRate, float gain) : IAudioPlayback
    {
        private readonly ConcurrentQueue<float> _written = new();
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int SampleRate { get; } = sampleRate;
        public float Gain { get; } = gain;
        public float[] Written => [.. _written];
        public bool Completed { get; private set; }
        public bool Stopped { get; private set; }

        public Task Completion => _done.Task;

        public void Write(float[] samples)
        {
            foreach (var sample in samples)
                _written.Enqueue(sample);
        }

        public void Complete()
        {
            Completed = true;
            _done.TrySetResult();
        }

        public void Fail(Exception error) => _done.TrySetException(error);

        public void Stop()
        {
            Stopped = true;
            _done.TrySetResult();
        }

        public void Dispose()
        {
        }
    }
}
