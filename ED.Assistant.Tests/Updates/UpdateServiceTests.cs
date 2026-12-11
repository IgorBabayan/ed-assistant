using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Updates;

namespace ED.Assistant.Tests.Updates;

/// <summary>The "Download and install" half of Settings' update button.</summary>
public sealed class UpdateServiceTests
{
    private static readonly UpdateRelease Release = new(new Version(1, 0, 43),
        new Uri("https://github.com/owner/repo/releases/tag/v1.0.43"),
        [new UpdateAsset("ED-Assistant-setup.exe", new Uri("https://example.invalid/setup.exe"), 10)]);

    [Fact]
    public async Task InstallAsync_NothingInstallable_ReturnsFalse_AndNeverStartsAnInstaller()
    {
        var installer = new FakeInstaller(asset: null);
        var service = new UpdateService(installer, new AlertService(new InAppNotificationService(),
            new NullDesktopNotifier()));

        Assert.False(await service.InstallAsync(Release));
        Assert.Equal(1, installer.Selections);
        Assert.Equal(0, installer.Starts);
    }

    [Fact]
    public async Task InstallAsync_LocalBuildWithoutPublicKey_NeverInstalls()
    {
        // The test host has no UpdatePublicKey metadata: even a matching asset must not be downloaded
        var installer = new FakeInstaller(Release.Assets[0]);
        var service = new UpdateService(installer, new AlertService(new InAppNotificationService(),
            new NullDesktopNotifier()));

        Assert.False(await service.InstallAsync(Release));
        Assert.Equal(0, installer.Starts);
    }

    private sealed class FakeInstaller(UpdateAsset? asset) : IUpdateInstaller
    {
        public int Selections { get; private set; }
        public int Starts { get; private set; }

        public UpdateAsset? SelectAsset(UpdateRelease release)
        {
            Selections++;
            return asset;
        }

        public void StartInstall(string downloadedFile) => Starts++;
    }
}
