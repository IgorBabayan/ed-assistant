namespace ED.Assistant.Plugins.NeuralTextToSpeech.Audio;

/// <summary>Plays mono float samples on the default output device.</summary>
internal interface IAudioPlayer : IDisposable
{
    /// <summary>Opens the device and starts playing; samples are written while it plays.</summary>
    IAudioPlayback Start(int sampleRate, float gain);
}

/// <summary>One utterance being played.</summary>
internal interface IAudioPlayback : IDisposable
{
    /// <summary>Queues samples (one generated sentence). The array must not change afterwards.</summary>
    void Write(float[] samples);

    /// <summary>Nothing more will be written: <see cref="Completion"/> ends once the queue has been heard.</summary>
    void Complete();

    /// <summary>Generation failed: stop at once and fault <see cref="Completion"/> with <paramref name="error"/>.</summary>
    void Fail(Exception error);

    /// <summary>Silences the device at once (cancellation). <see cref="Completion"/> then ends.</summary>
    void Stop();

    /// <summary>Ends when everything has been played, or with an error.</summary>
    Task Completion { get; }
}
