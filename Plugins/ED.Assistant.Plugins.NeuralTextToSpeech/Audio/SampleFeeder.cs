using System.Collections.Concurrent;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Audio;

/// <summary>
/// Hands generated sentences to the audio device's callback. One producer (<see cref="Add"/>,
/// <see cref="Complete"/>) and one consumer (<see cref="Fill"/>, on the audio thread) need no lock;
/// <see cref="Fill"/> doesn't allocate, so the audio thread never waits for the garbage collector.
/// </summary>
internal sealed class SampleFeeder(float gain)
{
    private readonly ConcurrentQueue<float[]> _chunks = new();
    private readonly float _gain = Math.Clamp(gain, 0f, 1f);
    private float[]? _current;
    private int _offset;
    private volatile bool _completed;

    /// <summary>Queues samples to play after the ones already queued. The array must not change afterwards.</summary>
    public void Add(float[] samples)
    {
        if (samples.Length > 0)
            _chunks.Enqueue(samples);
    }

    /// <summary>No more samples will be added: <see cref="Fill"/> reports the end once the queue is played.</summary>
    public void Complete() => _completed = true;

    /// <summary>
    /// Fills <paramref name="output"/> with the next samples at the feeder's gain, padding with silence
    /// when the generator hasn't caught up. Returns true once everything added before
    /// <see cref="Complete"/> has been handed out.
    /// </summary>
    public bool Fill(Span<float> output)
    {
        // Read first: if it was already set, every chunk had been queued before this call
        var completed = _completed;
        var written = 0;

        while (written < output.Length)
        {
            if (_current is null)
            {
                if (!_chunks.TryDequeue(out _current))
                    break;

                _offset = 0;
            }

            var count = Math.Min(_current.Length - _offset, output.Length - written);
            var source = _current.AsSpan(_offset, count);
            var target = output.Slice(written, count);

            if (_gain >= 1f)
            {
                source.CopyTo(target);
            }
            else
            {
                for (var i = 0; i < count; i++)
                    target[i] = source[i] * _gain;
            }

            written += count;
            _offset += count;
            if (_offset == _current.Length)
                _current = null;
        }

        output[written..].Clear();
        return completed && _current is null && _chunks.IsEmpty;
    }
}
