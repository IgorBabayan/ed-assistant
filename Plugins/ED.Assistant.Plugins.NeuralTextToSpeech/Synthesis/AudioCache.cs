namespace ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;

/// <summary>Synthesized speech: mono float samples at <see cref="SampleRate"/>.</summary>
internal sealed record SpeechAudio(float[] Samples, int SampleRate);

/// <summary>Voice, speed and text an <see cref="AudioCache"/> entry was synthesized for.</summary>
internal readonly record struct AudioCacheKey(string VoiceId, int Rate, string Text);

/// <summary>
/// Recently spoken announcements, least recently used dropped first. Most callouts repeat
/// ("Frame shift drive charging", sample progress, route steps): a hit replays at once with no
/// inference at all. Bounded by total samples, not entries, so memory stays predictable.
/// Volume is applied on playback, so one entry serves every volume. Thread-safe.
/// </summary>
internal sealed class AudioCache
{
    /// <summary>About 16 MB: three minutes of 22 kHz speech.</summary>
    public const int DefaultCapacitySamples = 4 * 1024 * 1024;

    private readonly Dictionary<AudioCacheKey, LinkedListNode<(AudioCacheKey Key, SpeechAudio Audio)>> _map = new();
    private readonly LinkedList<(AudioCacheKey Key, SpeechAudio Audio)> _recent = new();
    private readonly Lock _lock = new();
    private readonly int _capacity;
    private long _size;

    public AudioCache(int capacitySamples = DefaultCapacitySamples)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacitySamples, 1);
        _capacity = capacitySamples;
    }

    public int Count
    {
        get
        {
            lock (_lock)
                return _map.Count;
        }
    }

    /// <summary>Samples held, all entries together.</summary>
    public long Size
    {
        get
        {
            lock (_lock)
                return _size;
        }
    }

    public bool TryGet(AudioCacheKey key, out SpeechAudio audio)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _recent.Remove(node);
                _recent.AddFirst(node);
                audio = node.Value.Audio;
                return true;
            }
        }

        audio = null!;
        return false;
    }

    /// <summary>Stores <paramref name="audio"/>; empty audio and audio larger than the whole cache are not kept.</summary>
    public void Add(AudioCacheKey key, SpeechAudio audio)
    {
        var length = audio.Samples.Length;
        if (length == 0 || length > _capacity)
            return;

        lock (_lock)
        {
            if (_map.Remove(key, out var existing))
            {
                _recent.Remove(existing);
                _size -= existing.Value.Audio.Samples.Length;
            }

            while (_size + length > _capacity && _recent.Last is { } oldest)
            {
                _recent.RemoveLast();
                _map.Remove(oldest.Value.Key);
                _size -= oldest.Value.Audio.Samples.Length;
            }

            _map[key] = _recent.AddFirst((key, audio));
            _size += length;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _map.Clear();
            _recent.Clear();
            _size = 0;
        }
    }
}
