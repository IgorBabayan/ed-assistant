using System.Diagnostics;
using PortAudioSharp;
using PaStream = PortAudioSharp.Stream;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Audio;

/// <summary>
/// The default output device through PortAudio (WASAPI/MME, CoreAudio, ALSA), callback-driven: the device
/// pulls samples as it needs them, so nothing in this process sleeps or polls while speech plays.
/// PortAudio is initialized on the first utterance, never at startup.
/// </summary>
internal sealed class PortAudioPlayer : IAudioPlayer
{
    // PortAudio's stream functions aren't thread-safe against Initialize/Terminate
    private readonly Lock _lock = new();
    private bool _initialized;
    private bool _disposed;

    public IAudioPlayback Start(int sampleRate, float gain)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            EnsureInitialized();

            try
            {
                return new PortAudioPlayback(this, sampleRate, gain);
            }
            catch (PortAudioException ex)
            {
                // PortAudio lists the devices once, when initialized: one plugged in or removed since
                // (headset, USB DAC) shows up only after initializing it again
                Trace.WriteLine($"Neural TTS: opening the output device failed ({ex.Message}), scanning the devices again");
                Reinitialize();
                return new PortAudioPlayback(this, sampleRate, gain);
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
                return;

            _disposed = true;
            Terminate();
        }
    }

    private void EnsureInitialized()
    {
        if (_initialized)
            return;

        PortAudio.Initialize();
        _initialized = true;
    }

    private void Reinitialize()
    {
        Terminate();
        EnsureInitialized();
    }

    private void Terminate()
    {
        if (!_initialized)
            return;

        _initialized = false;
        try
        {
            PortAudio.Terminate();
        }
        catch (PortAudioException ex)
        {
            Trace.WriteLine($"Neural TTS: closing PortAudio failed: {ex.Message}");
        }
    }

    private sealed class PortAudioPlayback : IAudioPlayback
    {
        private readonly PortAudioPlayer _owner;
        private readonly SampleFeeder _feeder;
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly PaStream _stream;
        private int _stopped;
        private bool _disposed;

        // Called with _owner._lock held
        public PortAudioPlayback(PortAudioPlayer owner, int sampleRate, float gain)
        {
            _owner = owner;
            _feeder = new SampleFeeder(gain);

            var device = PortAudio.DefaultOutputDevice;
            if (device == PortAudio.NoDevice)
                throw new InvalidOperationException("No audio output device is available.");

            var info = PortAudio.GetDeviceInfo(device);
            var parameters = new StreamParameters
            {
                device = device,
                channelCount = 1,
                sampleFormat = SampleFormat.Float32,
                // The high latency: a buffer that survives the game hogging the CPU; speech doesn't need less
                suggestedLatency = info.defaultHighOutputLatency,
                hostApiSpecificStreamInfo = IntPtr.Zero
            };

            _stream = new PaStream(
                inParams: null,
                outParams: parameters,
                sampleRate: sampleRate,
                framesPerBuffer: PortAudio.FramesPerBufferUnspecified,
                streamFlags: StreamFlags.ClipOff,
                callback: OnAudio,
                userData: null!);

            try
            {
                // Called once the stream has gone quiet: after the last buffer was heard, or after Abort
                _stream.SetFinishedCallback(_ => _done.TrySetResult());
                _stream.Start();
            }
            catch
            {
                _stream.Dispose();
                throw;
            }
        }

        public Task Completion => _done.Task;

        public void Write(float[] samples) => _feeder.Add(samples);

        public void Complete() => _feeder.Complete();

        public void Fail(Exception error)
        {
            _done.TrySetException(error);
            Abort();
        }

        public void Stop()
        {
            Abort();
            _done.TrySetResult();
        }

        public void Dispose()
        {
            lock (_owner._lock)
            {
                if (_disposed)
                    return;

                _disposed = true;
                if (!_owner._initialized)
                    return; // Terminate already closed every stream

                try
                {
                    _stream.Dispose();
                }
                catch (PortAudioException ex)
                {
                    Trace.WriteLine($"Neural TTS: closing the audio stream failed: {ex.Message}");
                }
            }

            _done.TrySetResult();
        }

        private void Abort()
        {
            if (Interlocked.Exchange(ref _stopped, 1) != 0)
                return;

            lock (_owner._lock)
            {
                if (_disposed || !_owner._initialized)
                    return;

                try
                {
                    _stream.Abort();
                }
                catch (PortAudioException ex)
                {
                    // Already stopped on its own
                    Trace.WriteLine($"Neural TTS: stopping the audio stream: {ex.Message}");
                }
            }
        }

        // Audio thread: no locks, no allocations, no PortAudio calls
        private unsafe StreamCallbackResult OnAudio(IntPtr input, IntPtr output, uint frameCount,
            ref StreamCallbackTimeInfo timeInfo, StreamCallbackFlags statusFlags, IntPtr userData)
        {
            // Mono: one float per frame. Never throw here: an exception can't cross the native callback
            var buffer = new Span<float>((void*)output, (int)frameCount);
            return _feeder.Fill(buffer) ? StreamCallbackResult.Complete : StreamCallbackResult.Continue;
        }
    }
}
