using System.Diagnostics;

namespace ED.Assistant.Plugins.LinuxTextToSpeech;

// Plugin copy (plugins can't share code except through the Abstractions)
internal static class SpeechProcess
{
    private static readonly TimeSpan OutputTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Runs a short command and returns its standard output (voice lists).</summary>
    public static async Task<string> ReadOutputAsync(string fileName, IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(OutputTimeout);

        using var process = Start(fileName, args, redirectInput: false);
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return process.ExitCode == 0
            ? await stdout
            : throw new InvalidOperationException($"{fileName} exited with {process.ExitCode}: {(await stderr).Trim()}");
    }

    /// <summary>
    /// Runs a command until it exits. On cancellation the process is killed, <paramref name="onCancelled"/>
    /// runs (to stop speech a daemon is still playing) and <see cref="OperationCanceledException"/> is thrown.
    /// </summary>
    public static async Task RunAsync(string fileName, IReadOnlyList<string> args, string? input,
        CancellationToken cancellationToken, Action? onCancelled = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var process = Start(fileName, args, redirectInput: input is not null);
        // Drained so a chatty tool can't block on a full pipe
        var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);

        try
        {
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), cancellationToken);
                process.StandardInput.Close();
            }

            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            onCancelled?.Invoke();
            throw;
        }

        await stdout;
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{fileName} exited with {process.ExitCode}: {(await stderr).Trim()}");
    }

    public static string? FindOnPath(string fileName)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                     .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, fileName);
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    /// <summary>Normal speed doubled at +10 and halved at -10, the same curve on every engine.</summary>
    public static int WordsPerMinute(int normal, int rate)
        => (int)Math.Round(normal * Math.Pow(2, Math.Clamp(rate, SpeechOptions.MinRate, SpeechOptions.MaxRate) / 10.0));

    private static Process Start(string fileName, IReadOnlyList<string> args, bool redirectInput)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = redirectInput,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        return Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {fileName}.");
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone
        }
    }
}
