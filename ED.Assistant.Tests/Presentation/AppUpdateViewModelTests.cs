using ED.Assistant.Application.Updates;
using ED.Assistant.Presentation.ViewModels.Settings;

namespace ED.Assistant.Tests.Presentation;

/// <summary>Settings → General: "Check for updates" turns into "Download and install" when a release is found.</summary>
public sealed class AppUpdateViewModelTests
{
    private static readonly UpdateRelease Release =
        new(new Version(1, 0, 43), new Uri("https://github.com/owner/repo/releases/tag/v1.0.43"), []);

    [Fact]
    public void StartsAsCheckForUpdates_WithoutTouchingTheNetwork()
    {
        var service = new FakeUpdates();
        var vm = new AppUpdateViewModel(service);

        Assert.Equal(AppUpdateState.Idle, vm.State);
        Assert.Equal(AppUpdateViewModel.CheckText, vm.ButtonText);
        Assert.Equal("Current version: v1.0.42", vm.StatusText);
        Assert.False(vm.HasUpdate);
        Assert.True(vm.UpdateCommand.CanExecute(null));
        Assert.Equal(0, service.Checks);
    }

    [Fact]
    public async Task NewerRelease_TurnsTheButtonIntoDownloadAndInstall()
    {
        var service = new FakeUpdates { Release = Release };
        var vm = new AppUpdateViewModel(service);
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        await vm.UpdateCommand.ExecuteAsync(null);

        Assert.Equal(AppUpdateState.Available, vm.State);
        Assert.Equal(AppUpdateViewModel.InstallText, vm.ButtonText);
        Assert.Equal("v1.0.43 is available (current: v1.0.42)", vm.StatusText);
        Assert.Equal(new Version(1, 0, 43), vm.AvailableVersion);
        Assert.True(vm.HasUpdate);
        Assert.Equal(1, service.Checks);
        Assert.Empty(service.Installed);
        Assert.Contains(nameof(AppUpdateViewModel.ButtonText), changed);
        Assert.Contains(nameof(AppUpdateViewModel.ButtonIcon), changed);
    }

    [Fact]
    public async Task NoNewerRelease_SaysUpToDate_AndStaysACheckButton()
    {
        var service = new FakeUpdates();
        var vm = new AppUpdateViewModel(service);

        await vm.UpdateCommand.ExecuteAsync(null);

        Assert.Equal(AppUpdateState.UpToDate, vm.State);
        Assert.Equal(AppUpdateViewModel.CheckText, vm.ButtonText);
        Assert.Equal("You're up to date (v1.0.42)", vm.StatusText);
        Assert.False(vm.HasUpdate);
    }

    [Fact]
    public async Task SecondClick_InstallsTheFoundRelease_WithoutCheckingAgain()
    {
        var service = new FakeUpdates { Release = Release, InstallResult = true };
        var vm = new AppUpdateViewModel(service);

        await vm.UpdateCommand.ExecuteAsync(null);
        await vm.UpdateCommand.ExecuteAsync(null);

        Assert.Equal(1, service.Checks);
        Assert.Equal([Release], service.Installed);
        Assert.Equal(AppUpdateState.Installing, vm.State); // the app is shutting down
        Assert.False(vm.UpdateCommand.CanExecute(null));
    }

    [Fact]
    public async Task FailedInstall_KeepsTheReleaseOnOffer()
    {
        var service = new FakeUpdates { Release = Release, InstallResult = false };
        var vm = new AppUpdateViewModel(service);

        await vm.UpdateCommand.ExecuteAsync(null);
        await vm.UpdateCommand.ExecuteAsync(null);

        Assert.Equal(AppUpdateState.Available, vm.State);
        Assert.Equal(AppUpdateViewModel.InstallText, vm.ButtonText);
        Assert.True(vm.UpdateCommand.CanExecute(null));
    }

    [Fact]
    public async Task FailedCheck_ShowsTheError_AndCanBeRetried()
    {
        var service = new FakeUpdates { Failure = new HttpRequestException("No connection") };
        var vm = new AppUpdateViewModel(service);

        await vm.UpdateCommand.ExecuteAsync(null);

        Assert.Equal(AppUpdateState.Failed, vm.State);
        Assert.Equal("Update failed: No connection", vm.StatusText);
        Assert.Equal(AppUpdateViewModel.CheckText, vm.ButtonText);
        Assert.True(vm.UpdateCommand.CanExecute(null));

        service.Failure = null;
        service.Release = Release;
        await vm.UpdateCommand.ExecuteAsync(null);

        Assert.Equal(AppUpdateState.Available, vm.State);
    }

    [Fact]
    public async Task WhileChecking_TheButtonIsDisabled()
    {
        var pending = new TaskCompletionSource<UpdateRelease?>();
        var service = new FakeUpdates { Pending = pending };
        var vm = new AppUpdateViewModel(service);

        var running = vm.UpdateCommand.ExecuteAsync(null);

        Assert.Equal(AppUpdateState.Checking, vm.State);
        Assert.Equal("Checking…", vm.ButtonText);
        Assert.True(vm.IsBusy);
        Assert.False(vm.UpdateCommand.CanExecute(null));

        pending.SetResult(Release);
        await running;

        Assert.Equal(AppUpdateState.Available, vm.State);
        Assert.True(vm.UpdateCommand.CanExecute(null));
    }

    [Fact]
    public void LocalBuild_CannotCheck()
    {
        var vm = new AppUpdateViewModel(new FakeUpdates { IsSupported = false });

        Assert.False(vm.IsSupported);
        Assert.False(vm.UpdateCommand.CanExecute(null));
        Assert.Equal("Updates are only available in release builds", vm.StatusText);
    }

    internal sealed class FakeUpdates : IUpdateService
    {
        public Version CurrentVersion { get; } = new(1, 0, 42);
        public bool IsSupported { get; set; } = true;
        public UpdateRelease? Release { get; set; }
        public Exception? Failure { get; set; }
        public TaskCompletionSource<UpdateRelease?>? Pending { get; set; }
        public bool InstallResult { get; set; }
        public int Checks { get; private set; }
        public List<UpdateRelease> Installed { get; } = [];

        public Task<UpdateRelease?> FindNewerReleaseAsync(CancellationToken cancellationToken = default)
        {
            Checks++;
            if (Failure is not null)
                return Task.FromException<UpdateRelease?>(Failure);
            return Pending?.Task ?? Task.FromResult(Release);
        }

        public Task CheckAndInstallAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<bool> InstallAsync(UpdateRelease release, CancellationToken cancellationToken = default)
        {
            Installed.Add(release);
            return Task.FromResult(InstallResult);
        }
    }
}
