using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.JournalLoading;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Application.State;
using ED.Assistant.Application.Storage;
using ED.Assistant.Domain.Config;
using ED.Assistant.Domain.Events;

namespace ED.Assistant.Tests.Journal;

/// <summary>Loading the last days of journals: off the caller's (UI) thread, watcher paused and resumed.</summary>
public sealed class JournalLoaderServiceTests
{
    private sealed class Storage : ILogStorage
    {
        public SynchronizationContext? Context { get; private set; }
        public (string Folder, int Days)? Asked { get; private set; }

        public Task<JournalState> LoadLastLogsAsync(string logFolder, int days, CancellationToken cancellationToken = default)
        {
            Context = SynchronizationContext.Current;
            Asked = (logFolder, days);
            return Task.FromResult(new JournalState { FileName = "Journal.log" });
        }
    }

    private sealed class Store : IJournalStateStore
    {
        public JournalState CurrentState { get; private set; } = new();
        public event EventHandler<JournalState>? StateChanged;

        public void Update(JournalState state)
        {
            CurrentState = state;
            StateChanged?.Invoke(this, state);
        }
    }

    private sealed class NoSync : IEvaluatorSyncService
    {
        public event EventHandler? DataChanged { add { } remove { } }
        public Task SyncAsync(JournalState state, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Settings : ISettingsStorage
    {
        public event Action<AppSettings>? SettingsSaved { add { } remove { } }
        public Task SaveAsync(string filePath, AppSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AppSettings> LoadAsync(string filePath, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AppSettings { LogFolder = "/journals", ReadLogsForDays = 7 });
        public AppSettings Load(string filePath) => new() { LogFolder = "/journals", ReadLogsForDays = 7 };
    }

    private sealed class Paths : IPathFinder
    {
        public string GetPathToLogs() => "/default";
        public string GetConfigPath() => "/config/config.json";
    }

    private sealed class Watch : IJournalWatchService
    {
        public bool IsRunning { get; private set; } = true;
        public List<string> Calls { get; } = [];

        public Task StartAsync(string logFolder, CancellationToken cancellationToken = default)
        {
            Calls.Add("start " + logFolder);
            IsRunning = true;
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            Calls.Add("stop");
            IsRunning = false;
            return Task.CompletedTask;
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Stands in for the UI thread's context: everything posted to it runs inline.</summary>
    private sealed class UiContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }

    [Fact]
    public async Task Load_RunsOffTheCallersThread_AndPublishesTheState()
    {
        var storage = new Storage();
        var store = new Store();
        var watch = new Watch();
        using var loader = new JournalLoaderService(new Paths(), storage, store, new NoSync(), new Settings(), watch);
        var previous = SynchronizationContext.Current;
        var ui = new UiContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            await loader.LoadLastLogsAsync();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.NotSame(ui, storage.Context); // read on a pool thread, not the UI's
        Assert.Equal(("/journals", 7), storage.Asked);
        Assert.Equal("Journal.log", store.CurrentState.FileName);
        Assert.Equal(new[] { "stop", "start /journals" }, watch.Calls); // paused while reading, then resumed
    }
}
