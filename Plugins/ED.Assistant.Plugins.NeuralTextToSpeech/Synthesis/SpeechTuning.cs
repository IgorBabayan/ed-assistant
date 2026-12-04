using System.Runtime.InteropServices;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;

/// <summary>How the host's normalized options and this machine map onto sherpa-onnx.</summary>
internal static class SpeechTuning
{
    /// <summary>Speed factor: normal at 0, doubled at +10 and halved at -10, the same curve as the other engines.</summary>
    public static float Speed(int rate)
        => (float)Math.Pow(2, Math.Clamp(rate, SpeechOptions.MinRate, SpeechOptions.MaxRate) / 10.0);

    /// <summary>Sample gain for a 0…100 volume.</summary>
    public static float Gain(int volume)
        => Math.Clamp(volume, SpeechOptions.MinVolume, SpeechOptions.MaxVolume) / 100f;

    /// <summary>
    /// Inference threads: a quarter of the cores, 1 to 2. Announcements come while the game is running,
    /// so synthesis must never compete with it for the CPU; with one sentence at a time two threads
    /// already speak faster than real time.
    /// </summary>
    public static int Threads(int processorCount) => Math.Clamp(processorCount / 4, 1, 2);

    /// <summary>Whether the plugin ships native sherpa-onnx and PortAudio libraries for this system.</summary>
    public static bool IsPlatformSupported(OSPlatform os, Architecture architecture)
    {
        if (os == OSPlatform.Windows)
            return architecture == Architecture.X64;

        if (os == OSPlatform.Linux || os == OSPlatform.OSX)
            return architecture is Architecture.X64 or Architecture.Arm64;

        return false;
    }

    public static bool IsCurrentPlatformSupported()
    {
        var os = OperatingSystem.IsWindows() ? OSPlatform.Windows
            : OperatingSystem.IsLinux() ? OSPlatform.Linux
            : OperatingSystem.IsMacOS() ? OSPlatform.OSX
            : OSPlatform.Create("other");

        return IsPlatformSupported(os, RuntimeInformation.ProcessArchitecture);
    }
}
