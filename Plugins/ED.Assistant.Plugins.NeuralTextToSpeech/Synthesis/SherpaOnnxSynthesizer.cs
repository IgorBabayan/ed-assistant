using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using ED.Assistant.Plugins.NeuralTextToSpeech.Voices;
using SherpaOnnx;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;

/// <summary>
/// sherpa-onnx's offline TTS, in process. One model is loaded at a time (they take 60–350 MB):
/// switching to a voice of another model releases the previous one. Loading and generation share one
/// lock, so a model is never released while it is still speaking.
/// </summary>
internal sealed class SherpaOnnxSynthesizer : ISpeechSynthesizer
{
    // sherpa-onnx 2 reports a model it can't load by returning a null handle instead of throwing,
    // and any later call on that handle crashes the process: check the handle before using it
    private static readonly FieldInfo? HandleField =
        typeof(OfflineTts).GetField("_handle", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>False if a sherpa-onnx update renamed the field: a broken model would then crash instead of failing.</summary>
    internal static bool CanDetectFailedLoad => HandleField?.FieldType == typeof(HandleRef);

    private readonly Lock _lock = new();
    private readonly int _threads;
    private OfflineTts? _tts;
    private string? _loadedDirectory;
    private int _sampleRate;
    private bool _disposed;

    public SherpaOnnxSynthesizer() : this(SpeechTuning.Threads(Environment.ProcessorCount))
    {
    }

    internal SherpaOnnxSynthesizer(int threads) => _threads = threads;

    public int Load(VoiceModel model)
    {
        lock (_lock)
            return EnsureLoaded(model).SampleRate;
    }

    public SpeechAudio Synthesize(VoiceModel model, int speaker, float speed, string text, Func<float[], bool> onChunk)
    {
        lock (_lock)
        {
            var (tts, sampleRate) = EnsureLoaded(model);

            // Returning 0 from the callback stops generation after the current sentence.
            // An exception must never cross back into native code.
            OfflineTtsCallbackProgressWithArg callback = (samples, count, _, _) =>
            {
                try
                {
                    if (count <= 0)
                        return 1;

                    var chunk = new float[count];
                    Marshal.Copy(samples, chunk, 0, count);
                    return onChunk(chunk) ? 1 : 0;
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"Neural TTS: playing a generated sentence failed: {ex}");
                    return 0;
                }
            };

            var config = new OfflineTtsGenerationConfig { Sid = speaker, Speed = speed };
            var audio = tts.GenerateWithConfig(text, config, callback);
            try
            {
                // Null handle: generation failed (sherpa-onnx logs why); report silence, not a crash
                return audio.Handle == IntPtr.Zero
                    ? new SpeechAudio([], sampleRate)
                    : new SpeechAudio(audio.Samples, audio.SampleRate > 0 ? audio.SampleRate : sampleRate);
            }
            finally
            {
                audio.Dispose();
                GC.KeepAlive(callback);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            Unload();
        }
    }

    /// <summary>The native configuration for <paramref name="model"/>.</summary>
    internal static OfflineTtsConfig BuildConfig(VoiceModel model, int threads)
    {
        var lexicon = string.Join(',', model.Lexicons);
        var config = new OfflineTtsConfig
        {
            RuleFsts = string.Join(',', model.RuleFsts),
            RuleFars = string.Join(',', model.RuleFars),
            // One sentence per callback: the first sentence plays while the next is generated
            MaxNumSentences = 1
        };

        config.Model.NumThreads = threads;
        config.Model.Debug = 0;
        config.Model.Provider = "cpu";

        if (model.Kind == VoiceModelKind.Kokoro)
        {
            config.Model.Kokoro.Model = model.ModelPath;
            config.Model.Kokoro.Voices = model.VoicesPath ?? string.Empty;
            config.Model.Kokoro.Tokens = model.TokensPath;
            config.Model.Kokoro.Lexicon = lexicon;
        }
        else
        {
            config.Model.Vits.Model = model.ModelPath;
            config.Model.Vits.Tokens = model.TokensPath;
            config.Model.Vits.Lexicon = lexicon;
        }

        return config;
    }

    private (OfflineTts Tts, int SampleRate) EnsureLoaded(VoiceModel model)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!model.IsUsable)
            throw new InvalidOperationException($"Voice model '{model.Key}' can't be used: {model.Problem}.");

        if (_tts is not null && string.Equals(_loadedDirectory, model.Directory, StringComparison.Ordinal))
            return (_tts, _sampleRate);

        Unload();

        var stopwatch = Stopwatch.StartNew();
        var tts = new OfflineTts(BuildConfig(model, _threads));
        if (!IsCreated(tts))
        {
            tts.Dispose();
            throw new InvalidOperationException(
                $"sherpa-onnx couldn't load the voice model '{model.Key}'. Check that the folder holds a complete Piper (VITS) or Kokoro model.");
        }

        _tts = tts;
        _loadedDirectory = model.Directory;
        _sampleRate = tts.SampleRate;
        Trace.WriteLine($"Neural TTS: loaded {model.Key} ({_sampleRate} Hz, {_threads} thread(s)) in {stopwatch.ElapsedMilliseconds} ms");
        return (tts, _sampleRate);
    }

    private void Unload()
    {
        _tts?.Dispose();
        _tts = null;
        _loadedDirectory = null;
        _sampleRate = 0;
    }

    private static bool IsCreated(OfflineTts tts)
        => HandleField?.GetValue(tts) is not HandleRef handle || handle.Handle != IntPtr.Zero;
}
