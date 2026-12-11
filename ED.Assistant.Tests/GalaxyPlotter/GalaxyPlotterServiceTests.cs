using System.Net;
using System.Text;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.GalaxyPlotter;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;
using ED.Assistant.Plugins.GalaxyPlotter.Services;
using ED.Assistant.Plugins.GalaxyPlotter.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using static ED.Assistant.Tests.GalaxyPlotter.GalaxySamples;
using ED.Assistant.Tests.MarketConnector;

namespace ED.Assistant.Tests.GalaxyPlotter;

/// <summary>Importing a Galaxy Plotter route, keeping it, and ticking systems off as the host's journal arrives in them.</summary>
public sealed class GalaxyPlotterServiceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-galaxy-");
    private readonly FakeHost _host = new();

    public void Dispose() => _folder.Delete(recursive: true);

    private sealed class FakeHost : IPluginHost
    {
        public event EventHandler? JournalChanged;
        public event EventHandler<PluginJournalBatch>? JournalLinesRead;
        public int LineListeners => JournalLinesRead?.GetInvocationList().Length ?? 0;

        public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult("");

        public void Changed() => JournalChanged?.Invoke(this, EventArgs.Empty);

        /// <summary>One live journal line of <paramref name="eventName"/> in <paramref name="system"/>.</summary>
        public void Event(string eventName, string system) => JournalLinesRead?.Invoke(this, new PluginJournalBatch("Journal.log", 0, 1,
            [new PluginJournalEntry(eventName, $$"""{"timestamp":"2026-12-10T16:00:00Z","event":"{{eventName}}","StarSystem":"{{system}}","SystemAddress":1}""")]));
    }

    private sealed class MemoryStore(GalaxyRoute? saved = null) : IGalaxyRouteStore
    {
        public GalaxyRoute? Saved { get; private set; } = saved;
        public int Saves { get; private set; }
        public GalaxyRoute? Load() => Saved;
        public void Save(GalaxyRoute? route) { Saved = route; Saves++; }
    }

    private sealed class FakeSpansh(Func<string, string> reply) : IGalaxyPlotterClient
    {
        public List<string> Jobs { get; } = [];

        public Task<byte[]> GetResultsAsync(string job, CancellationToken cancellationToken = default)
        {
            Jobs.Add(job);
            return Task.FromResult(Encoding.UTF8.GetBytes(reply(job)));
        }
    }

    private sealed class FailingSpansh : IGalaxyPlotterClient
    {
        public Task<byte[]> GetResultsAsync(string job, CancellationToken cancellationToken = default) =>
            throw new GalaxyPlotterException("Spansh can't be reached. Check the connection and try again.");
    }

    private sealed class Handler(params Func<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        private int _next;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(replies[Math.Min(_next++, replies.Length - 1)]());
        }
    }

    private sealed class FakeContext(string folder) : IPluginContext
    {
        public string PluginDirectory => folder;
        public string DataDirectory => folder;
        public string DatabasePath => Path.Combine(folder, "app.db");
        public IPluginSettings<T> GetSettings<T>() where T : class, new() => new MemorySettings<T>(new T());
    }

    private (GalaxyPlotterService Service, MemoryStore Store, FakeSpansh Spansh) Create(GalaxyRoute? saved = null, string reply = Reply)
    {
        var store = new MemoryStore(saved);
        var spansh = new FakeSpansh(_ => reply);
        return (new GalaxyPlotterService(store, spansh, _host), store, spansh);
    }

    [Fact]
    public async Task ImportLink_FetchesTheRoute_AndKeepsIt()
    {
        var (service, store, spansh) = Create();
        using var _ = service;
        var changes = 0;
        service.Changed += (_, _) => changes++;

        var result = await service.ImportLinkAsync("  " + Link + "  ");

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal("Imported 4 systems: 1 refuel stop, 2 neutron stars.", result.Message);
        Assert.Equal(new[] { Job }, spansh.Jobs);
        var route = Assert.IsType<GalaxyRoute>(service.Current);
        Assert.Equal(("Preia Phoe PT-R d4-96 → Colonia", Link), (route.Name, route.Source));
        Assert.Equal(Systems, route.Jumps.Select(j => j.System));
        Assert.Same(route, store.Saved);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task ImportLink_NotAGalaxyPlotterLink_OrNotARoute()
    {
        var (service, _, spansh) = Create(reply: """{"result":{"jumps":[]}}""");
        using var _ = service;

        var refused = await service.ImportLinkAsync("https://spansh.co.uk/riches/results/" + Job);
        Assert.False(refused.IsSuccess);
        Assert.Contains("Galaxy Plotter results page", refused.Message);
        Assert.Empty(spansh.Jobs);

        var empty = await service.ImportLinkAsync(Job);
        Assert.Equal((false, "The Spansh route has no systems."), (empty.IsSuccess, empty.Message));
        Assert.Null(service.Current);

        using var offline = new GalaxyPlotterService(new MemoryStore(), new FailingSpansh(), _host);
        var failed = await offline.ImportLinkAsync(Link);
        Assert.Equal((false, "Spansh can't be reached. Check the connection and try again."), (failed.IsSuccess, failed.Message));
    }

    [Fact]
    public async Task ImportLink_InTheStartSystem_TicksIt()
    {
        var (service, _, _) = Create();
        using var _ = service;
        _host.Event("Location", Systems[0]);

        await service.ImportLinkAsync(Link);

        Assert.Equal(new[] { Systems[0] }, service.Current!.Visited);
        Assert.Equal(Systems[1], service.Current.Next?.System);
    }

    [Fact]
    public async Task Arriving_TicksTheSystem_OnlyOnceAndOnlyOnTheRoute()
    {
        var (service, store, _) = Create();
        using var _ = service;
        await service.ImportLinkAsync(Link);
        var saves = store.Saves;
        var changes = 0;
        service.Changed += (_, _) => changes++;

        _host.Event("FSDJump", Systems[1]);
        _host.Event("Location", Systems[1]);   // the game reloads in the same system
        _host.Event("FSDJump", "Achenar");     // not on the route
        _host.Event("CarrierJump", "colonia");
        _host.Event("Scan", Systems[2]);       // not an arrival

        Assert.Equal(new[] { Systems[1], "Colonia" }, service.Current!.Visited);
        Assert.Equal(Systems[0], service.Current.Next?.System);
        Assert.Equal((2, saves + 2), (changes, store.Saves));
    }

    [Fact]
    public async Task ManualTicks_AndClear()
    {
        var (service, store, _) = Create();
        using var _ = service;
        await service.ImportLinkAsync(Link);

        service.SetVisited("Colonia", true);
        Assert.True(service.Current!.IsVisited("Colonia"));
        service.SetVisited("Colonia", false);
        Assert.Empty(service.Current.Visited);

        service.Clear();
        Assert.Null(service.Current);
        Assert.Null(store.Saved);

        // Nothing to clear or tick: no change
        var changes = 0;
        service.Changed += (_, _) => changes++;
        service.Clear();
        service.SetVisited("Colonia", true);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void SavedRoute_IsBackAtStart_AndDisposeStopsListening()
    {
        var saved = new GalaxyRoute("Saved", "x", DateTime.UtcNow, [new GalaxyJump("Sol", false, false)]);
        var (service, _, _) = Create(saved);

        Assert.Same(saved, service.Current);
        Assert.Equal(GalaxyPlotterService.ArrivalEvents.Length, _host.LineListeners);
        Assert.True(service.StartAsync(CancellationToken.None).IsCompletedSuccessfully);

        service.Dispose();
        Assert.Equal(0, _host.LineListeners);
    }

    [Fact]
    public void RouteName_AndCounts()
    {
        Assert.Equal("Sol", GalaxyPlotterService.RouteName([new GalaxyJump("Sol", false, false)]));
        Assert.Equal("Sol → Sirius", GalaxyPlotterService.RouteName([new GalaxyJump("Sol", false, false), new GalaxyJump("Sirius", true, true)]));
        Assert.Equal(("1 system", "0 systems", "1,200 refuel stops"),
            (GalaxyPlotterService.Plural(1, "system"), GalaxyPlotterService.Plural(0, "system"), GalaxyPlotterService.Plural(1200, "refuel stop")));
    }

    [Fact]
    public async Task Store_KeepsTheRouteAndItsTicks_InThePluginDataFolder()
    {
        var path = Path.Combine(_folder.FullName, GalaxyRouteStore.FileName);
        var route = new GalaxyRoute("Sol → Sirius", "link", new DateTime(2026, 12, 10, 16, 0, 0, DateTimeKind.Utc),
            [new GalaxyJump("Sol", false, false), new GalaxyJump("Alpha Centauri", true, true), new GalaxyJump("Sirius", false, true)], ["Sol"]);

        var store = new GalaxyRouteStore(new FakeContext(_folder.FullName));
        Assert.Null(store.Load());
        store.Save(route);
        await store.Saving;
        Assert.True(File.Exists(path));

        var read = new GalaxyRouteStore(path).Load()!;
        Assert.Equal((route.Name, route.Source, route.Imported), (read.Name, read.Source, read.Imported));
        Assert.Equal(route.Jumps, read.Jumps);
        Assert.Equal(new[] { "Sol" }, read.Visited);
        Assert.Equal((1, 2), (read.RefuelCount, read.NeutronCount));

        store.Save(null);
        await store.Saving;
        Assert.False(File.Exists(path));

        File.WriteAllText(path, "{ broken");
        Assert.Null(new GalaxyRouteStore(path).Load());

        // A file without systems is no route; one without "Visited" starts with nothing visited
        File.WriteAllText(path, """{"Name":"Empty","Source":"x","Imported":"2026-12-10T16:00:00Z","Jumps":[]}""");
        Assert.Null(new GalaxyRouteStore(path).Load());
        File.WriteAllText(path, """{"Name":"Old","Source":"x","Imported":"2026-12-10T16:00:00Z","Jumps":[{"System":"Sol","Refuel":true,"Neutron":false},{"System":" ","Refuel":false,"Neutron":false}]}""");
        var old = new GalaxyRouteStore(path).Load()!;
        Assert.Equal(new GalaxyJump("Sol", true, false), Assert.Single(old.Jumps));
        Assert.Empty(old.Visited);
    }

    [Fact]
    public async Task Store_OnlyTheNewestRoute_ReachesTheDisk()
    {
        var path = Path.Combine(_folder.FullName, GalaxyRouteStore.FileName);
        var store = new GalaxyRouteStore(path);
        var route = new GalaxyRoute("R", "x", DateTime.UtcNow, [new GalaxyJump("Sol", false, false), new GalaxyJump("Sirius", false, false)]);

        store.Save(route);
        store.Save(route.WithVisited("Sol"));
        var last = route.WithVisited("Sol").WithVisited("Sirius");
        store.Save(last);
        await store.Saving;

        Assert.Same(last, store.Load());
        Assert.Equal(new[] { "Sol", "Sirius" }, new GalaxyRouteStore(path).Load()!.Visited);
    }

    [Fact]
    public async Task Client_WaitsWhileSpanshPlots_ThenReturnsTheResult()
    {
        var handler = new Handler(
            () => new HttpResponseMessage(HttpStatusCode.Accepted),
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Reply) });
        var client = new GalaxyPlotterClient(() => new HttpClient(handler), TimeSpan.Zero);

        var json = await client.GetResultsAsync(Job);

        Assert.Equal(Reply, Encoding.UTF8.GetString(json));
        Assert.Equal(new[] { GalaxyPlotterFormat.ResultsApi + Job, GalaxyPlotterFormat.ResultsApi + Job }, handler.Urls);
    }

    [Fact]
    public async Task Client_ExplainsWhatWentWrong()
    {
        var gone = new GalaxyPlotterClient(() => new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.NotFound))), TimeSpan.Zero);
        Assert.Contains("no route for this link", (await Assert.ThrowsAsync<GalaxyPlotterException>(() => gone.GetResultsAsync(Job))).Message);

        var broken = new GalaxyPlotterClient(() => new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.InternalServerError))), TimeSpan.Zero);
        Assert.Contains("Spansh answered 500", (await Assert.ThrowsAsync<GalaxyPlotterException>(() => broken.GetResultsAsync(Job))).Message);

        var offline = new GalaxyPlotterClient(() => new HttpClient(new Handler(() => throw new HttpRequestException("no network"))), TimeSpan.Zero);
        Assert.Contains("can't be reached", (await Assert.ThrowsAsync<GalaxyPlotterException>(() => offline.GetResultsAsync(Job))).Message);

        var busy = new GalaxyPlotterClient(() => new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.Accepted))), TimeSpan.Zero);
        Assert.Contains("still plotting", (await Assert.ThrowsAsync<GalaxyPlotterException>(() => busy.GetResultsAsync(Job))).Message);
    }

    [Fact]
    public void Plugin_RegistersOneServiceForThePageAndStartup()
    {
        var plugin = new GalaxyPlotterPlugin();
        var services = new ServiceCollection();
        services.AddSingleton<IPluginHost>(_host);
        plugin.ConfigureServices(services, new FakeContext(_folder.FullName));
        using var provider = services.BuildServiceProvider();

        var service = provider.GetRequiredService<IGalaxyPlotterService>();
        Assert.Same(service, Assert.Single(provider.GetServices<IPluginBackgroundService>()));
        Assert.IsType<GalaxyRouteStore>(provider.GetRequiredService<IGalaxyRouteStore>());
        Assert.IsType<GalaxyPlotterClient>(provider.GetRequiredService<IGalaxyPlotterClient>());
        Assert.NotNull(provider.GetRequiredService<GalaxyPlotterViewModel>());
        // The groups' state is kept in the plugin's own settings
        Assert.NotNull(provider.GetRequiredService<IPluginSettings<GalaxyPlotterViewState>>());

        var page = Assert.Single(plugin.GetPages());
        Assert.Equal(("Galaxy plotter", typeof(GalaxyPlotterViewModel), PluginPageGroups.Exploration), (page.Title, page.ViewModelType, page.Group));
        Assert.Equal(("galaxy-plotter", "Galaxy plotter"), (plugin.Id, plugin.Name));
    }
}
