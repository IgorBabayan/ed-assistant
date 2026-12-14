using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Application.JournalLoading;
using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Domain.Config;
using ED.Assistant.Presentation.ViewModels.Shell;

namespace ED.Assistant.Tests.Presentation;

public sealed class JournalSessionViewModelTests : IDisposable
{
    private readonly string _journals = Directory.CreateTempSubdirectory("ed-journals-").FullName;
    private readonly string _missing = Path.Combine(Path.GetTempPath(), "ed-missing-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _calls = [];
    private readonly FakeSettingsStorage _storage = new();
    private readonly FakeWatch _watch;
    private readonly FakeLoader _loader;

    public JournalSessionViewModelTests()
    {
        _watch = new FakeWatch(_calls);
        _loader = new FakeLoader(_calls);
    }

    public void Dispose() => Directory.Delete(_journals, recursive: true);

    private JournalSessionViewModel Create(string? defaultLogs = null)
        => new(_storage, new FakePathFinder(defaultLogs ?? _missing), _watch, _loader);

    [Fact]
    public void Defaults_HideTheWarningUntilTheSettingsAreRead()
    {
        using var vm = Create();

        Assert.True(vm.IsJournalFolderConfigured);
        Assert.False(vm.IsJournalFolderMissing);
        Assert.False(vm.IsAutoWatchEnabled);
        Assert.Equal("Auto watch inactive", vm.WatchStatus);
        Assert.Equal("Enable Auto Watch", vm.AutoWatchActionText);
        Assert.Null(vm.OpenSettingsCommand);
        Assert.Null(vm.ImportCommand);
    }

    [Fact]
    public async Task ApplyAsync_MissingFolder_ShowsTheWarning()
    {
        using var vm = Create();

        await vm.ApplyAsync(new AppSettings { LogFolder = _missing });

        Assert.False(vm.IsJournalFolderConfigured);
        Assert.True(vm.IsJournalFolderMissing);
        Assert.Equal("Journal folder not set", vm.JournalFolderStatus);
        Assert.Equal(_missing, vm.JournalFolder);
        Assert.Equal(new[] { "stop" }, _calls);
    }

    [Fact]
    public async Task ApplyAsync_NoFolderSet_UsesTheGameDefault()
    {
        using var vm = Create(defaultLogs: _journals);

        await vm.ApplyAsync(new AppSettings { LogFolder = null });

        Assert.True(vm.IsJournalFolderConfigured);
        Assert.Equal("Journal folder set", vm.JournalFolderStatus);
        Assert.Equal(_journals, vm.JournalFolder);
    }

    [Fact]
    public async Task ApplyAsync_AutoWatchOn_StartsWatchingTheFolder()
    {
        using var vm = Create();

        await vm.ApplyAsync(new AppSettings { LogFolder = _journals, IsAutoWatchEnable = true });

        Assert.Equal(new[] { $"start:{_journals}" }, _calls);
        Assert.True(vm.IsAutoWatchEnabled);
        Assert.Equal("Auto watch active", vm.WatchStatus);
        Assert.Equal("Disable Auto Watch", vm.AutoWatchActionText);
    }

    [Fact]
    public async Task ApplyAsync_WatcherFails_ReportsIt()
    {
        using var vm = Create();
        _watch.StartError = new IOException("boom");

        await vm.ApplyAsync(new AppSettings { LogFolder = _journals, IsAutoWatchEnable = true });

        Assert.False(vm.IsAutoWatchEnabled);
        Assert.Equal("Auto watch failed: boom", vm.WatchStatus);
    }

    [Fact]
    public async Task ToggleAutoWatch_SavesTheSettingAndStartsOrStopsTheWatcher()
    {
        using var vm = Create();
        _storage.Current = new AppSettings { LogFolder = _journals, ReadLogsForDays = 3 };

        await vm.ToggleAutoWatchCommand.ExecuteAsync(null);

        Assert.True(_storage.Current.IsAutoWatchEnable);
        Assert.Equal(3, _storage.Current.ReadLogsForDays); // the rest of the settings is kept
        Assert.True(vm.IsAutoWatchEnabled);

        await vm.ToggleAutoWatchCommand.ExecuteAsync(null);

        Assert.False(_storage.Current.IsAutoWatchEnable);
        Assert.False(vm.IsAutoWatchEnabled);
        Assert.Equal(2, _storage.Saves);
        Assert.Equal(new[] { $"start:{_journals}", "stop" }, _calls);
    }

    [Fact]
    public async Task ChooseJournalFolder_SavesTheFolderAndReadsIt()
    {
        using var vm = Create();
        _storage.Current = new AppSettings { LogFolder = _missing, IsAutoWatchEnable = true };
        vm.AttachShell(Shell(() => Task.FromResult<string?>(_journals)));

        await vm.ChooseJournalFolderCommand.ExecuteAsync(null);

        Assert.Equal(_journals, _storage.Current.LogFolder);
        Assert.True(_storage.Current.IsAutoWatchEnable);
        Assert.True(vm.IsJournalFolderConfigured);

        // Stop watching the old folder, read the new one, then watch it
        Assert.Equal(new[] { "stop", "load", $"start:{_journals}" }, _calls);
    }

    [Fact]
    public async Task ChooseJournalFolder_FolderCantBeRead_ReportsItInsteadOfThrowing()
    {
        // An exception leaving the command closed the app (Linux, a folder whose journals couldn't be read)
        using var vm = Create();
        _storage.Current = new AppSettings { LogFolder = _missing, IsAutoWatchEnable = true };
        _loader.Error = new InvalidOperationException("No journal files");
        var reported = new List<string>();
        vm.LoadFailed += reported.Add;
        vm.AttachShell(Shell(() => Task.FromResult<string?>(_journals)));

        await vm.ChooseJournalFolderCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "No journal files" }, reported);
        // The choice is kept and the folder still watched: the game may write its first journal there
        Assert.Equal(_journals, _storage.Current.LogFolder);
        Assert.Equal(new[] { "stop", "load", $"start:{_journals}" }, _calls);
        Assert.True(vm.IsAutoWatchEnabled);
    }

    [Fact]
    public async Task ChooseJournalFolder_Read_ReportsNothing()
    {
        using var vm = Create();
        var reported = new List<string>();
        vm.LoadFailed += reported.Add;
        vm.AttachShell(Shell(() => Task.FromResult<string?>(_journals)));

        await vm.ChooseJournalFolderCommand.ExecuteAsync(null);

        Assert.Empty(reported);
    }

    [Fact]
    public async Task ChooseJournalFolder_Cancelled_ChangesNothing()
    {
        using var vm = Create();
        vm.AttachShell(Shell(() => Task.FromResult<string?>(null)));

        await vm.ChooseJournalFolderCommand.ExecuteAsync(null);

        Assert.Equal(0, _storage.Saves);
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task ChooseJournalFolder_BeforeTheShellIsAttached_DoesNothing()
    {
        using var vm = Create();

        await vm.ChooseJournalFolderCommand.ExecuteAsync(null);

        Assert.Equal(0, _storage.Saves);
        Assert.Empty(_calls);
    }

    [Fact]
    public void AttachShell_ExposesTheShellCommands()
    {
        using var vm = Create();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        var shell = Shell(() => Task.FromResult<string?>(null));
        vm.AttachShell(shell);

        Assert.Same(shell.OpenSettings, vm.OpenSettingsCommand);
        Assert.Same(shell.Import, vm.ImportCommand);
        Assert.Contains(nameof(vm.OpenSettingsCommand), changed);
        Assert.Contains(nameof(vm.ImportCommand), changed);
    }

    [Fact]
    public async Task RefreshJournal_ReadsTheLatestLogs()
    {
        using var vm = Create();

        await vm.RefreshJournalCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "load" }, _calls);
    }

    [Fact]
    public async Task RefreshJournal_FolderCantBeRead_ReportsItInsteadOfThrowing()
    {
        using var vm = Create();
        _loader.Error = new DirectoryNotFoundException("gone");
        var reported = new List<string>();
        vm.LoadFailed += reported.Add;

        await vm.RefreshJournalCommand.ExecuteAsync(null);

        Assert.Equal(new[] { "gone" }, reported);
    }

    [Fact]
    public void LoadError_IsShownInTheStatusBar()
        => Assert.Equal("Journal load failed: gone", MainWindowViewModel.FormatLoadError("gone"));

    private static ShellCommands Shell(Func<Task<string?>> pick)
        => new(new RelayCommand(() => { }), new RelayCommand(() => { }), pick);

    private sealed class FakeSettingsStorage : ISettingsStorage
    {
        public AppSettings Current { get; set; } = new();
        public int Saves { get; private set; }

        public event Action<AppSettings>? SettingsSaved;

        public Task SaveAsync(string filePath, AppSettings settings, CancellationToken cancellationToken = default)
        {
            Current = settings;
            Saves++;
            SettingsSaved?.Invoke(settings);
            return Task.CompletedTask;
        }

        public Task<AppSettings> LoadAsync(string filePath, CancellationToken cancellationToken = default)
            => Task.FromResult(Current);

        public AppSettings Load(string filePath) => Current;
    }

    private sealed class FakePathFinder(string logs) : IPathFinder
    {
        public string GetPathToLogs() => logs;
        public string GetConfigPath() => "config.json";
    }

    private sealed class FakeWatch(List<string> calls) : IJournalWatchService
    {
        public Exception? StartError { get; set; }
        public bool IsRunning { get; private set; }

        public Task StartAsync(string logFolder, CancellationToken cancellationToken = default)
        {
            if (StartError is not null)
                throw StartError;

            calls.Add($"start:{logFolder}");
            IsRunning = true;
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            calls.Add("stop");
            IsRunning = false;
            return Task.CompletedTask;
        }

        public void Dispose() { }
    }

    private sealed class FakeLoader(List<string> calls) : IJournalLoaderService
    {
        public Exception? Error { get; set; }

        public Task LoadLastLogsAsync(CancellationToken cancellationToken = default)
        {
            calls.Add("load");
            return Error is null ? Task.CompletedTask : Task.FromException(Error);
        }
    }
}
