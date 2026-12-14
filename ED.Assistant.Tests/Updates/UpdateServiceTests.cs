using System.Net;
using System.Text;
using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Updates;

namespace ED.Assistant.Tests.Updates;

/// <summary>Finding a newer GitHub release and the "Download and install" half of Settings' update button.</summary>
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

    private const string Repo = "owner/repo";
    private const string LatestUrl = "https://github.com/owner/repo/releases/latest";

    [Fact]
    public async Task FindNewerRelease_SameVersion_UsesOnlyTheRedirect_AndNoApiRequest()
    {
        // The user's case: installed 1.0.87, latest release 1.0.87. The API (60 requests/hour) is never asked
        var network = new FakeNetwork { Latest = Redirect("v1.0.87") };
        var service = CreateService(network, new Version(1, 0, 87, 0));

        Assert.Null(await service.FindNewerReleaseAsync());
        Assert.Equal([$"HEAD {LatestUrl}"], network.Requests);
    }

    [Fact]
    public async Task FindNewerRelease_OlderLatest_ReturnsNull()
    {
        var network = new FakeNetwork { Latest = Redirect("v1.0.80") };
        var service = CreateService(network, new Version(1, 0, 87));

        Assert.Null(await service.FindNewerReleaseAsync());
        Assert.Single(network.Requests);
    }

    [Fact]
    public async Task FindNewerRelease_NewerTag_ReadsThatReleasesAssetsFromTheApi()
    {
        var network = new FakeNetwork
        {
            Latest = Redirect("v1.0.88"),
            Api = () => Json("""
                {"tag_name":"v1.0.88","html_url":"https://github.com/owner/repo/releases/tag/v1.0.88",
                 "assets":[{"name":"ED-Assistant-setup.exe","browser_download_url":"https://example.invalid/setup.exe","size":42}]}
                """)
        };
        var service = CreateService(network, new Version(1, 0, 87));

        var release = await service.FindNewerReleaseAsync();

        Assert.NotNull(release);
        Assert.Equal(new Version(1, 0, 88), release.Version);
        Assert.Equal(new UpdateAsset("ED-Assistant-setup.exe", new Uri("https://example.invalid/setup.exe"), 42),
            Assert.Single(release.Assets));
        Assert.Equal(
            [$"HEAD {LatestUrl}", "GET https://api.github.com/repos/owner/repo/releases/tags/v1.0.88"],
            network.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task FindNewerRelease_RateLimitedApi_ThrowsAReadableMessage(HttpStatusCode status)
    {
        var network = new FakeNetwork { Latest = Redirect("v1.0.88"), Api = () => new HttpResponseMessage(status) };
        var service = CreateService(network, new Version(1, 0, 87));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => service.FindNewerReleaseAsync());

        Assert.Equal(UpdateService.RateLimitedMessage, ex.Message);
        Assert.Equal(status, ex.StatusCode);
    }

    [Fact]
    public async Task FindNewerRelease_NothingPublished_ReturnsNull()
    {
        // Without releases /releases/latest redirects to the plain /releases page
        var network = new FakeNetwork
        {
            Latest = () => new HttpResponseMessage(HttpStatusCode.Found)
                { Headers = { Location = new Uri("https://github.com/owner/repo/releases") } }
        };
        var service = CreateService(network, new Version(1, 0, 87));

        Assert.Null(await service.FindNewerReleaseAsync());
        Assert.Single(network.Requests);
    }

    [Fact]
    public async Task FindNewerRelease_UnknownRepository_ReturnsNull()
    {
        var network = new FakeNetwork { Latest = () => new HttpResponseMessage(HttpStatusCode.NotFound) };
        var service = CreateService(network, new Version(1, 0, 87));

        Assert.Null(await service.FindNewerReleaseAsync());
    }

    [Fact]
    public async Task FindNewerRelease_LocalBuild_MakesNoRequest()
    {
        var network = new FakeNetwork();
        var service = new UpdateService(new FakeInstaller(null), CreateAlerts(), repository: null,
            new Version(1, 0, 87), network);

        Assert.False(service.IsSupported);
        Assert.Null(await service.FindNewerReleaseAsync());
        Assert.Empty(network.Requests);
    }

    [Fact]
    public async Task CheckAndInstall_RateLimitedAtStartup_NeverThrows_AndInstallsNothing()
    {
        var installer = new FakeInstaller(Release.Assets[0]);
        var network = new FakeNetwork { Latest = () => new HttpResponseMessage(HttpStatusCode.TooManyRequests) };
        var service = new UpdateService(installer, CreateAlerts(), Repo, new Version(1, 0, 87), network);

        await service.CheckAndInstallAsync();

        Assert.Equal(0, installer.Selections);
        Assert.Equal(0, installer.Starts);
    }

    [Theory]
    [InlineData("https://github.com/owner/repo/releases/tag/v1.0.87", "v1.0.87")]
    [InlineData("https://github.com/owner/repo/releases/tag/v1.0.87/", "v1.0.87")]
    [InlineData("/owner/repo/releases/tag/1.2.3", "1.2.3")]
    [InlineData("https://github.com/owner/repo/releases", null)]
    [InlineData("https://github.com/owner/repo/releases/tag/", null)]
    public void ParseReleaseTag_ReadsTheTagFromTheRedirect(string location, string? expected)
        => Assert.Equal(expected, UpdateService.ParseReleaseTag(new Uri(location, UriKind.RelativeOrAbsolute)));

    [Fact]
    public void ParseReleaseTag_NoLocation_ReturnsNull() => Assert.Null(UpdateService.ParseReleaseTag(null));

    private static UpdateService CreateService(FakeNetwork network, Version current)
        => new(new FakeInstaller(null), CreateAlerts(), Repo, current, network);

    private static AlertService CreateAlerts() => new(new InAppNotificationService(), new NullDesktopNotifier());

    private static Func<HttpResponseMessage> Redirect(string tag) => () => new HttpResponseMessage(HttpStatusCode.Found)
    {
        Headers = { Location = new Uri($"https://github.com/owner/repo/releases/tag/{tag}") }
    };

    private static HttpResponseMessage Json(string json)
        => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class FakeNetwork : HttpMessageHandler
    {
        public Func<HttpResponseMessage>? Latest { get; init; }
        public Func<HttpResponseMessage>? Api { get; init; }
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!.ToString();
            Requests.Add($"{request.Method} {uri}");

            var respond = uri == LatestUrl && request.Method == HttpMethod.Head ? Latest
                : uri.StartsWith("https://api.github.com/", StringComparison.Ordinal) ? Api
                : null;

            return Task.FromResult(respond?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.InternalServerError));
        }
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
