using ED.Assistant.Application.JournalLoading;

namespace ED.Assistant.Tests.Journal;

/// <summary>TryLoadLastLogsAsync: commands get why the journals weren't read instead of an exception.</summary>
public sealed class JournalLoaderExtensionsTests
{
    private sealed class Loader(Func<CancellationToken, Task> load) : IJournalLoaderService
    {
        public Task LoadLastLogsAsync(CancellationToken cancellationToken = default) => load(cancellationToken);
    }

    [Fact]
    public async Task Read_ReturnsNull()
    {
        var loader = new Loader(_ => Task.CompletedTask);

        Assert.Null(await loader.TryLoadLastLogsAsync());
    }

    [Theory]
    [InlineData(typeof(DirectoryNotFoundException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(IOException))]
    public async Task Failed_ReturnsTheReason(Type type)
    {
        var loader = new Loader(_ => Task.FromException((Exception)Activator.CreateInstance(type, "why")!));

        Assert.Equal("why", await loader.TryLoadLastLogsAsync());
    }

    [Fact]
    public async Task ThrowsSynchronously_ReturnsTheReason()
    {
        var loader = new Loader(_ => throw new InvalidOperationException("sync"));

        Assert.Equal("sync", await loader.TryLoadLastLogsAsync());
    }

    [Fact]
    public async Task Cancelled_StillThrows()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        var loader = new Loader(token => Task.FromCanceled(token));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loader.TryLoadLastLogsAsync(cancellation.Token));
    }

    [Fact]
    public async Task CancelledInsideWithoutTheCallersToken_ReturnsTheReason()
    {
        // A timeout inside the load is a failure to report, not the caller cancelling
        var loader = new Loader(_ => Task.FromException(new TaskCanceledException("timed out")));

        Assert.Equal("timed out", await loader.TryLoadLastLogsAsync());
    }
}
