using ED.Assistant.Plugins.NeuralTextToSpeech.Voices;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;

/// <summary>Turns text into samples with a voice model. Blocking: call it off the caller's thread.</summary>
internal interface ISpeechSynthesizer : IDisposable
{
    /// <summary>Loads <paramref name="model"/> (unless it is the loaded one) and returns its sample rate.</summary>
    int Load(VoiceModel model);

    /// <summary>
    /// Synthesizes <paramref name="text"/> one sentence at a time, handing each sentence's samples to
    /// <paramref name="onChunk"/> as soon as it is ready, so playback starts after the first sentence.
    /// <paramref name="onChunk"/> returns false to stop early. Returns every sample generated.
    /// </summary>
    SpeechAudio Synthesize(VoiceModel model, int speaker, float speed, string text, Func<float[], bool> onChunk);
}
