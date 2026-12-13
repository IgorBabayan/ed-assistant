using Avalonia.Controls;
using ED.Assistant.Application.Instance;

namespace ED.Assistant.Tests.Instance;

/// <summary>Only one copy of the app runs: a later start brings the running window to the front and quits.</summary>
public sealed class SingleInstanceTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly string _lockDirectory =
        Path.Combine(Path.GetTempPath(), "ed-assistant-tests", Guid.NewGuid().ToString("N"));

    // Short: on macOS the pipe is a socket whose path is capped at 104 bytes
    private readonly string _pipeName = "eda-t-" + Guid.NewGuid().ToString("N")[..12];

    public void Dispose()
    {
        try
        {
            Directory.Delete(_lockDirectory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void FirstStartOwnsTheLock()
    {
        using var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName);

        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryAcquire(_lockDirectory, _pipeName));
    }

    [Fact]
    public void LockIsFreeAgainAfterExit()
    {
        SingleInstance.TryAcquire(_lockDirectory, _pipeName)!.Dispose();

        using var next = SingleInstance.TryAcquire(_lockDirectory, _pipeName);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task SecondStartBringsTheFirstToFront()
    {
        using var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Listen(() => activated.TrySetResult());

        Assert.True(await SingleInstance.SignalPrimaryAsync(_pipeName, Wait));
        await activated.Task.WaitAsync(Wait);
    }

    [Fact]
    public async Task EveryLaterStartIsAnswered()
    {
        using var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        var count = 0;
        first.Listen(() => Interlocked.Increment(ref count));

        for (var i = 0; i < 3; i++)
            Assert.True(await SingleInstance.SignalPrimaryAsync(_pipeName, Wait));

        Assert.Equal(3, Volatile.Read(ref count));
    }

    [Fact]
    public async Task FailedActivationKeepsListening()
    {
        using var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        var calls = 0;
        first.Listen(() =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("window gone");
        });

        Assert.True(await SingleInstance.SignalPrimaryAsync(_pipeName, Wait));
        Assert.True(await SingleInstance.SignalPrimaryAsync(_pipeName, Wait));
        Assert.Equal(2, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task NothingRunningNothingAnswers()
        => Assert.False(await SingleInstance.SignalPrimaryAsync(_pipeName, TimeSpan.FromMilliseconds(200)));

    [Fact]
    public async Task ExitedCopyNoLongerAnswers()
    {
        var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        first.Listen(() => { });
        first.Dispose();

        Assert.False(await SingleInstance.SignalPrimaryAsync(_pipeName, TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void ClaimWhenNoneRuns()
    {
        using var instance = Claim(attempts: 1);
        Assert.NotNull(instance);
    }

    [Fact]
    public async Task ClaimWhenOneRunsActivatesItAndYields()
    {
        using var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Listen(() => activated.TrySetResult());

        Assert.Null(Claim(attempts: 3));
        await activated.Task.WaitAsync(Wait);
    }

    [Fact]
    public void ClaimYieldsToASilentLockHolder()
    {
        // Lock held, no pipe: a copy that hangs must not get a second one next to it on the same database
        using var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;

        Assert.Null(Claim(attempts: 2));
    }

    [Fact]
    public async Task ClaimTakesOverWhenTheRunningCopyExits()
    {
        // e.g. an update restarts the app while the old copy is still shutting down
        var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        var exit = Task.Run(async () =>
        {
            await Task.Delay(150);
            first.Dispose();
        });

        using var instance = Claim(attempts: 50);
        await exit;

        Assert.NotNull(instance);
    }

    [Fact]
    public async Task ShuttingDownCopyKeepsTheLockButNoLongerAnswers()
    {
        using var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        var activations = 0;
        first.Listen(() => Interlocked.Increment(ref activations));

        first.StopListening();

        Assert.False(await SingleInstance.SignalPrimaryAsync(_pipeName, TimeSpan.FromMilliseconds(200)));
        Assert.Null(SingleInstance.TryAcquire(_lockDirectory, _pipeName));
        Assert.Equal(0, Volatile.Read(ref activations));
    }

    [Fact]
    public void StopListeningTwiceAndThenDisposeIsSafe()
    {
        var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        first.Listen(() => { });

        first.StopListening();
        first.StopListening();
        first.Dispose();

        using var next = SingleInstance.TryAcquire(_lockDirectory, _pipeName);
        Assert.NotNull(next);
    }

    [Fact]
    public async Task UpdateRelaunchDuringShutdownStartsInsteadOfYielding()
    {
        // The old copy is still disposing its services when the installer starts the new one: the new one must
        // wait for the lock, not get told to quit by the copy that is leaving
        var first = SingleInstance.TryAcquire(_lockDirectory, _pipeName)!;
        var activations = 0;
        first.Listen(() => Interlocked.Increment(ref activations));
        first.StopListening();

        var exit = Task.Run(async () =>
        {
            await Task.Delay(300);
            first.Dispose();
        });

        using var instance = Claim(attempts: 50);
        await exit;

        Assert.NotNull(instance);
        Assert.Equal(0, Volatile.Read(ref activations));
    }

    [Fact]
    public void PipeNameIsPerUser()
    {
        Assert.Equal(SingleInstance.PipeNameFor("igor"), SingleInstance.PipeNameFor("IGOR"));
        Assert.NotEqual(SingleInstance.PipeNameFor("igor"), SingleInstance.PipeNameFor("someone"));
        Assert.StartsWith("ed-assistant-", SingleInstance.PipeNameFor("igor"));
        Assert.True(SingleInstance.PipeNameFor("a very long user name indeed").Length <= 32);
    }

    [Theory]
    [InlineData(WindowState.Minimized, WindowState.Normal, WindowState.Normal)]
    [InlineData(WindowState.Minimized, WindowState.Maximized, WindowState.Maximized)]
    [InlineData(WindowState.Minimized, WindowState.FullScreen, WindowState.FullScreen)]
    [InlineData(WindowState.Minimized, WindowState.Minimized, WindowState.Normal)]
    [InlineData(WindowState.Maximized, WindowState.Normal, WindowState.Maximized)] // not minimized: left alone
    [InlineData(WindowState.Normal, WindowState.Maximized, WindowState.Normal)]
    public void MinimizedWindowComesBackAsItWas(WindowState current, WindowState lastShown, WindowState expected)
        => Assert.Equal(expected, WindowActivation.RestoredState(current, lastShown));

    private SingleInstance? Claim(int attempts)
        => SingleInstance.Claim(_lockDirectory, _pipeName, attempts,
            retryDelay: TimeSpan.FromMilliseconds(20), connectTimeout: TimeSpan.FromMilliseconds(100));
}
