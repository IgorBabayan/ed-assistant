using ED.Assistant.Plugins;
using ED.Assistant.Plugins.MarketConnector;
using ED.Assistant.Plugins.MarketConnector.Carrier;
using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Edsm;
using ED.Assistant.Plugins.MarketConnector.Frontier;
using ED.Assistant.Plugins.MarketConnector.Inara;
using ED.Assistant.Plugins.MarketConnector.Pages;
using ED.Assistant.Plugins.MarketConnector.Services;
using ED.Assistant.Plugins.MarketConnector.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>Settings → Frontier, and the plugin's wiring.</summary>
public sealed class FrontierSettingsViewModelTests : IDisposable
{
    private readonly FakeSession _session = new(signedIn: false);
    private readonly FakeCapi _capi = new FakeCapi().Answer(CapiClient.Profile, CapiSamples.Profile());
    private readonly FakeStatus _status = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-market-");

    public void Dispose() => _folder.Delete(recursive: true);

    private sealed class FakeStatus : IStationDataStatus
    {
        public string? LastResult { get; set; }
        public event EventHandler? Changed { add { } remove { } }
    }

    private FrontierSettingsViewModel Page() => new(_session, _capi, _status);

    [Fact]
    public async Task SignedOut_OffersSignIn_AndShowsTheLastResult()
    {
        _status.LastResult = "Sent market of Jameson Memorial to EDDN (16:30).";
        var page = Page();

        await page.LoadAsync(CancellationToken.None);

        Assert.False(page.IsSignedIn);
        Assert.Equal(FrontierSettingsViewModel.SignedOutText, page.AccountText);
        Assert.Equal(_status.LastResult, page.LastResult);
        Assert.True(page.SignInCommand.CanExecute(null));
        Assert.False(page.SignOutCommand.CanExecute(null));
    }

    [Fact]
    public async Task SignIn_ShowsTheCommander()
    {
        var page = Page();
        await page.LoadAsync(CancellationToken.None);

        await page.SignInCommand.ExecuteAsync(null);

        Assert.Equal(1, _session.SignIns);
        Assert.True(page.IsSignedIn);
        Assert.Equal("Signed in to Frontier as CMDR Jameson.", page.AccountText);
        Assert.Null(page.ErrorText);
        Assert.False(page.SignInCommand.CanExecute(null));
        Assert.True(page.SignOutCommand.CanExecute(null));
    }

    [Fact]
    public async Task SignIn_WithoutProfile_IsStillSignedIn()
    {
        _capi.Fail(CapiClient.Profile, new CapiException("down"));
        var page = Page();

        await page.SignInCommand.ExecuteAsync(null);

        Assert.Equal("Signed in to Frontier.", page.AccountText);
        Assert.Null(page.ErrorText);
    }

    [Fact]
    public async Task RefusedSignIn_ShowsWhy()
    {
        _session.SignInError = new FrontierAuthException("Frontier refused the sign-in: User declined");
        var page = Page();

        await page.SignInCommand.ExecuteAsync(null);

        Assert.False(page.IsSignedIn);
        Assert.Equal("Frontier refused the sign-in: User declined", page.ErrorText);
        Assert.False(page.IsBusy);
    }

    [Fact]
    public async Task SignOut_ForgetsTheAccount()
    {
        _session.IsSignedIn = true;
        _session.SetCommander("Jameson");
        var page = Page();
        await page.LoadAsync(CancellationToken.None);

        page.SignOutCommand.Execute(null);

        Assert.False(_session.IsSignedIn);
        Assert.Equal(FrontierSettingsViewModel.SignedOutText, page.AccountText);
    }

    private sealed class Context(string folder) : IPluginContext
    {
        public string PluginDirectory => folder;
        public string DataDirectory => folder;
        public string DatabasePath => Path.Combine(folder, "db.sqlite");
        public IPluginSettings<T> GetSettings<T>() where T : class, new() => new MemorySettings<T>(new T());
    }

    [Fact]
    public void Plugin_AddsTheFrontierTab_First()
    {
        var titles = new MarketConnectorPlugin().GetSettingsPages().Select(p => p.Title);

        Assert.Equal(["Frontier", "EDDN", "EDSM", "Inara"], titles);
    }

    [Fact]
    public void Plugin_ResolvesItsServices_DockingEddnEdsmInaraAndCarrier()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IPluginHost>(new FakeJournalHost());
        new MarketConnectorPlugin().ConfigureServices(services, new Context(_folder.FullName));
        using var provider = services.BuildServiceProvider();

        var background = provider.GetServices<IPluginBackgroundService>().ToArray();
        Assert.Equal(6, background.Length);
        Assert.Contains(provider.GetRequiredService<IStationDataStatus>(), background.Cast<object>());
        Assert.Contains(provider.GetRequiredService<IEddnStatus>(), background.Cast<object>());
        Assert.Same(provider.GetRequiredService<IEddnStatus>(), provider.GetRequiredService<IEddnOutbox>());
        Assert.Contains(background, b => b is SystemDataService);
        Assert.NotNull(provider.GetRequiredService<EddnSettingsViewModel>());
        Assert.Contains(provider.GetRequiredService<IEdsmStatus>(), background.Cast<object>());
        Assert.Contains(provider.GetRequiredService<IInaraStatus>(), background.Cast<object>());
        Assert.Contains(provider.GetRequiredService<ICarrierData>(), background.Cast<object>());
        Assert.False(provider.GetRequiredService<IFrontierSession>().IsSignedIn);
        Assert.NotNull(provider.GetRequiredService<FrontierSettingsViewModel>());
        Assert.NotNull(provider.GetRequiredService<EdsmSettingsViewModel>());
        Assert.NotNull(provider.GetRequiredService<InaraSettingsViewModel>());
        Assert.NotNull(provider.GetRequiredService<CarrierPageViewModel>());
    }

    [Fact]
    public void Plugin_AddsTheCarrierCargoPage()
    {
        var page = Assert.Single(new MarketConnectorPlugin().GetPages());

        Assert.Equal("Carrier Cargo", page.Title);
        Assert.Equal(typeof(CarrierPageViewModel), page.ViewModelType);
    }
}
