using System.Runtime.CompilerServices;

namespace ED.Assistant.Tests;

/// <summary>Feeds in-memory journal lines to the async loaders.</summary>
internal static class TestLines
{
    public static async IAsyncEnumerable<string> From(params string[] lines)
    {
        foreach (var line in lines)
        {
            await Task.Yield();
            yield return line;
        }
    }

    public static async IAsyncEnumerable<string> Cancellable(IEnumerable<string> lines,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return line;
        }
    }
}
