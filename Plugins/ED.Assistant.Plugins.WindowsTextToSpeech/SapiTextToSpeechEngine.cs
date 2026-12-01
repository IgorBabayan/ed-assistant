using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ED.Assistant.Plugins.WindowsTextToSpeech;

/// <summary>
/// Windows speech (SAPI 5) through its COM automation object <c>SAPI.SpVoice</c>, in process:
/// no PowerShell per utterance and no extra assemblies. SAPI objects are apartment-threaded,
/// so the voice lives on one STA thread created on first use; every call is marshalled there.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class SapiTextToSpeechEngine : ITextToSpeechEngine, IDisposable
{
    private const string ProgId = "SAPI.SpVoice";

    // SpeechVoiceSpeakFlags
    private const int SvsfAsync = 1;
    private const int SvsfPurgeBeforeSpeak = 2;
    private const int SvsfIsNotXml = 16;

    // WaitUntilDone slice: how quickly a cancellation is noticed while speaking
    private const int PollMilliseconds = 100;

    private static readonly Lazy<Type?> VoiceType = new(() => Type.GetTypeFromProgID(ProgId, throwOnError: false));

    // object, not dynamic: only the SAPI calls themselves are late-bound
    private readonly BlockingCollection<Action<object>> _work = new();
    private readonly Lock _startLock = new();
    private Thread? _thread;
    private string? _appliedVoiceId;
    private object? _defaultToken; // used on the STA thread only
    private bool _disposed;

    public string Id => "windows-sapi";
    public string Name => "Windows (SAPI)";

    public bool IsAvailable => VoiceType.Value is not null;

    public Task<IReadOnlyList<SpeechVoice>> GetVoicesAsync(CancellationToken cancellationToken = default)
        => InvokeAsync<IReadOnlyList<SpeechVoice>>(voice =>
        {
            var result = new List<SpeechVoice>();
            dynamic tokens = voice.GetVoices();
            int count = tokens.Count;
            for (var i = 0; i < count; i++)
            {
                dynamic token = tokens.Item(i);
                string id = token.Id;
                string name = token.GetDescription();
                string? language = TryGetAttribute((object)token, "Language");
                result.Add(new SpeechVoice(id, name, SapiLanguage.ToCulture(language)));
            }

            return result;
        }, cancellationToken);

    public async Task SpeakAsync(string text, SpeechOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options = options.Normalize();

        await InvokeAsync(voice =>
        {
            ApplyVoice((object)voice, options.VoiceId);
            voice.Rate = options.Rate;     // SAPI uses the same -10…10 scale
            voice.Volume = options.Volume; // and 0…100
            voice.Speak(text, SvsfAsync | SvsfPurgeBeforeSpeak | SvsfIsNotXml);
            return true;
        }, cancellationToken);

        try
        {
            // Each check blocks the STA thread for at most one slice, so Stop below waits at most that long
            while (!await InvokeAsync(voice => (bool)voice.WaitUntilDone(PollMilliseconds), CancellationToken.None))
                cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            await StopAsync();
            throw;
        }
    }

    public void Dispose()
    {
        lock (_startLock)
        {
            if (_disposed)
                return;

            _disposed = true;
            _work.CompleteAdding();
        }
    }

    private Task StopAsync() => InvokeAsync(voice =>
    {
        voice.Speak(string.Empty, SvsfAsync | SvsfPurgeBeforeSpeak);
        return true;
    }, CancellationToken.None);

    // Looking a voice up walks every installed token: only do it when the choice changed
    private void ApplyVoice(object comVoice, string? voiceId)
    {
        if (string.Equals(_appliedVoiceId, voiceId, StringComparison.Ordinal))
            return;

        dynamic voice = comVoice;
        // A new SpVoice starts with the voice chosen in Windows settings: remember it for "System default"
        _defaultToken ??= (object)voice.Voice;

        if (voiceId is null)
        {
            voice.Voice = (dynamic)_defaultToken;
        }
        else
        {
            dynamic tokens = voice.GetVoices();
            int count = tokens.Count;
            for (var i = 0; i < count; i++)
            {
                dynamic token = tokens.Item(i);
                if (string.Equals((string)token.Id, voiceId, StringComparison.OrdinalIgnoreCase))
                {
                    voice.Voice = token;
                    break;
                }
            }
        }

        // Also when the saved voice was uninstalled: the current one stays and the lookup isn't repeated
        _appliedVoiceId = voiceId;
    }

    private static string? TryGetAttribute(object comToken, string name)
    {
        try
        {
            dynamic token = comToken;
            return (string?)token.GetAttribute(name);
        }
        catch (COMException)
        {
            return null;
        }
    }

    private Task<T> InvokeAsync<T>(Func<dynamic, T> action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureStarted();

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _work.Add(voice =>
            {
                try
                {
                    completion.TrySetResult(action(voice));
                }
                catch (Exception ex)
                {
                    completion.TrySetException(ex);
                }
            }, cancellationToken);
        }
        catch (InvalidOperationException)
        {
            throw new ObjectDisposedException(nameof(SapiTextToSpeechEngine));
        }

        return completion.Task;
    }

    private void EnsureStarted()
    {
        if (Volatile.Read(ref _thread) is not null)
            return;

        lock (_startLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_thread is not null)
                return;

            var thread = new Thread(Run) { IsBackground = true, Name = "ED Assistant SAPI voice" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _thread = thread;
        }
    }

    private void Run()
    {
        object? voice = null;
        try
        {
            var type = VoiceType.Value ?? throw new PlatformNotSupportedException("Windows speech (SAPI) is not installed.");
            voice = Activator.CreateInstance(type)!;
            foreach (var work in _work.GetConsumingEnumerable())
                work(voice);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[sapi] voice thread failed: {ex}");
            FailPending(ex);
        }
        finally
        {
            if (_defaultToken is not null && Marshal.IsComObject(_defaultToken))
                Marshal.FinalReleaseComObject(_defaultToken);

            if (voice is not null && Marshal.IsComObject(voice))
                Marshal.FinalReleaseComObject(voice);
        }
    }

    // Without a voice, every queued and future call fails instead of waiting forever
    private void FailPending(Exception ex)
    {
        lock (_startLock)
        {
            _disposed = true;
            _work.CompleteAdding();
        }

        var failure = new InvalidOperationException("Windows speech is unavailable.", ex);
        foreach (var work in _work.GetConsumingEnumerable())
        {
            try
            {
                work(new FailingVoice(failure));
            }
            catch
            {
                // The work item reports its own failure
            }
        }
    }

    // Stand-in passed to pending work items so their TaskCompletionSource ends with an exception
    private sealed class FailingVoice(Exception failure) : System.Dynamic.DynamicObject
    {
        public override bool TryGetMember(System.Dynamic.GetMemberBinder binder, out object? result) => throw failure;
        public override bool TrySetMember(System.Dynamic.SetMemberBinder binder, object? value) => throw failure;
        public override bool TryInvokeMember(System.Dynamic.InvokeMemberBinder binder, object?[]? args, out object? result) => throw failure;
    }
}
