using System.Collections.Concurrent;
using ED.Assistant.Plugins;

namespace ED.Assistant.Tests.Speech;

/// <summary>Records what it is asked to say. With <see cref="Hold"/> set, every utterance waits for cancellation.</summary>
internal sealed class FakeSpeechEngine(string id, bool isAvailable = true) : ITextToSpeechEngine
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public string Id { get; } = id;
    public string Name => "Fake " + Id;
    public bool IsAvailable { get; set; } = isAvailable;
    public bool IsReady { get; set; } = true;

    public IReadOnlyList<SpeechVoice> Voices { get; set; } = [];

    /// <summary>Utterances wait until cancelled, like a long sentence being spoken.</summary>
    public bool Hold { get; set; }

    public ConcurrentQueue<(string Text, SpeechOptions Options)> Spoken { get; } = new();
    public ConcurrentQueue<string> Cancelled { get; } = new();

    private readonly SemaphoreSlim _started = new(0);
    private readonly SemaphoreSlim _finished = new(0);

    public Task<IReadOnlyList<SpeechVoice>> GetVoicesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(Voices);

    public async Task SpeakAsync(string text, SpeechOptions options, CancellationToken cancellationToken = default)
    {
        try
        {
            _started.Release();
            if (Hold)
            {
                try
                {
                    await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    Cancelled.Enqueue(text);
                    throw;
                }
            }

            Spoken.Enqueue((text, options));
        }
        finally
        {
            _finished.Release();
        }
    }

    public async Task WaitStartedAsync()
    {
        if (!await _started.WaitAsync(Timeout))
            throw new TimeoutException("The engine was never asked to speak.");
    }

    public async Task WaitFinishedAsync(int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            if (!await _finished.WaitAsync(Timeout))
                throw new TimeoutException($"Only {i} of {count} utterances finished.");
        }
    }
}
