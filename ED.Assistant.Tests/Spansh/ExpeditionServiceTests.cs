using System.Net;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.Spansh;
using ED.Assistant.Plugins.Spansh.Routes;
using ED.Assistant.Plugins.Spansh.Services;
using ED.Assistant.Plugins.Spansh.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using ED.Assistant.Tests.MarketConnector;

namespace ED.Assistant.Tests.Spansh;

/// <summary>Importing a Spansh route, keeping it, and ticking stops off as the host's journal arrives in them.</summary>
public sealed class ExpeditionServiceTests : IDisposable
{
    private const string Job = "9B0B4F4E-6F2B-11EF-9B3A-6B3F1D2A0C11";
    private const string Riches = """
        {"result":[
          {"name":"Sol","jumps":0,"bodies":[{"name":"Sol 3","subtype":"Earth-like world","estimated_mapping_value":1000}]},
          {"name":"Alpha Centauri","jumps":1,"bodies":[]},
          {"name":"Sirius","jumps":2,"bodies":[]}]}
        """;

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-spansh-");
    private readonly FakeHost _host = new();

    public void Dispose() => _folder.Delete(recursive: true);

    internal sealed class FakeHost : IPluginHost
    {
        public event EventHandler? JournalChanged;
        public event EventHandler<PluginJournalBatch>? JournalLinesRead;
        public int LineListeners => JournalLinesRead?.GetInvocationList().Length ?? 0;

        public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult("");

        public void Changed() => JournalChanged?.Invoke(this, EventArgs.Empty);

        /// <summary>One live journal line of <paramref name="eventName"/> in <paramref name="system"/>.</summary>
        public void Event(string eventName, string system) => JournalLinesRead?.Invoke(this, new PluginJournalBatch("Journal.log", 0, 1,
            [new PluginJournalEntry(eventName, $$"""{"timestamp":"2026-12-04T06:00:00Z","event":"{{eventName}}","StarSystem":"{{system}}","SystemAddress":1}""")]));
    }

    private sealed class MemoryStore(Expedition? saved = null) : IExpeditionStore
    {
        public Expedition? Saved { get; private set; } = saved;
        public int Saves { get; private set; }
        public Expedition? Load() => Saved;
        public void Save(Expedition? expedition) { Saved = expedition; Saves++; }
    }

    private sealed class FakeSpansh(Func<string, string> reply) : ISpanshClient
    {
        public Task<string> GetResultsAsync(string job, CancellationToken cancellationToken = default) => Task.FromResult(reply(job));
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

    private (ExpeditionService Service, MemoryStore Store) Create(Expedition? saved = null, string reply = Riches)
    {
        var store = new MemoryStore(saved);
        return (new ExpeditionService(store, new FakeSpansh(_ => reply), _host), store);
    }

    [Fact]
    public async Task ImportLink_FetchesTheRoute_AndKeepsIt()
    {
        var (service, store) = Create();
        using var _ = service;
        var changes = 0;
        service.Changed += (_, _) => changes++;

        var result = await service.ImportLinkAsync("https://spansh.co.uk/riches/results/" + Job);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal("Imported 3 systems.", result.Message);
        var route = Assert.IsType<Expedition>(service.Current);
        Assert.Equal(("Road to Riches · 3 systems", ExpeditionKind.RoadToRiches), (route.Name, route.Kind));
        Assert.Same(route, store.Saved);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task ImportLink_NotALink_OrNotARoute()
    {
        var (service, _) = Create(reply: "{\"result\":[]}");
        using var _ = service;

        Assert.False((await service.ImportLinkAsync("https://example.com")).IsSuccess);
        var result = await service.ImportLinkAsync(Job);
        Assert.Equal((false, "The Spansh route has no systems."), (result.IsSuccess, result.Message));
        Assert.Null(service.Current);
    }

    [Fact]
    public async Task ImportFile_ReadsTheCsv_InTheSystemWeAreIn()
    {
        var (service, _) = Create();
        using var _ = service;
        _host.Event("Location", "Alpha Centauri");
        var path = Path.Combine(_folder.FullName, "Bubble loop.csv");
        File.WriteAllText(path, "System Name,Jumps\nSol,0\nAlpha Centauri,1\nSirius,2\n");

        var result = await service.ImportFileAsync(path);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(("Bubble loop", ExpeditionKind.Route), (service.Current!.Name, service.Current.Kind));
        // Already there: that stop is visited
        Assert.Equal(new[] { "Alpha Centauri" }, service.Current.Visited);

        Assert.False((await service.ImportFileAsync(Path.Combine(_folder.FullName, "missing.csv"))).IsSuccess);
    }

    [Fact]
    public async Task Arriving_TicksTheStop_OnlyOnceAndOnlyOnTheRoute()
    {
        var (service, store) = Create();
        using var _ = service;
        await service.ImportLinkAsync(Job);
        var saves = store.Saves;
        var changes = 0;
        service.Changed += (_, _) => changes++;

        _host.Event("FSDJump", "Sol");
        _host.Event("Location", "Sol");        // the game reloads in the same system
        _host.Event("FSDJump", "Achenar");     // not on the route
        _host.Event("CarrierJump", "sirius");
        _host.Event("Scan", "Alpha Centauri"); // not an arrival

        Assert.Equal(new[] { "Sol", "Sirius" }, service.Current!.Visited);
        Assert.Equal("Alpha Centauri", service.Current.Next?.System);
        Assert.Equal((2, saves + 2), (changes, store.Saves));
    }

    [Fact]
    public async Task ManualTicks_AndClear()
    {
        var (service, store) = Create();
        using var _ = service;
        await service.ImportLinkAsync(Job);

        service.SetVisited("Sirius", true);
        Assert.True(service.Current!.IsVisited("Sirius"));
        service.SetVisited("Sirius", false);
        Assert.Empty(service.Current.Visited);

        service.Clear();
        Assert.Null(service.Current);
        Assert.Null(store.Saved);
    }

    [Fact]
    public void SavedRoute_IsBackAtStart_AndDisposeStopsListening()
    {
        var saved = new Expedition("Saved", ExpeditionKind.Route, "x", DateTime.UtcNow, [new ExpeditionStop("Sol", 0, [])]);
        var (service, _) = Create(saved);

        Assert.Same(saved, service.Current);
        Assert.Equal(ExpeditionService.ArrivalEvents.Length, _host.LineListeners);
        Assert.True(service.StartAsync(CancellationToken.None).IsCompletedSuccessfully);

        service.Dispose();
        Assert.Equal(0, _host.LineListeners);
    }

    [Fact]
    public async Task Store_KeepsTheRouteAndItsTicks_InThePluginDataFolder()
    {
        var path = Path.Combine(_folder.FullName, ExpeditionStore.FileName);
        var route = new Expedition("Saved", ExpeditionKind.Exobiology, "link", new DateTime(2026, 12, 4, 6, 0, 0, DateTimeKind.Utc),
            [new ExpeditionStop("Sol", 0, [new ExpeditionBody("Sol 3", "Earth-like world", 19_010_800, "Stratum Tectonicas")]),
             new ExpeditionStop("Sirius", 2, [])], ["Sirius"]);

        var store = new ExpeditionStore(new FakeContext(_folder.FullName));
        Assert.Null(store.Load());
        store.Save(route);
        await store.Saving;
        Assert.True(File.Exists(path));

        var read = new ExpeditionStore(path).Load()!;
        Assert.Equal((route.Name, route.Kind, route.Source, route.Imported), (read.Name, read.Kind, read.Source, read.Imported));
        Assert.Equal(route.Stops[0].Bodies, read.Stops[0].Bodies);
        Assert.Equal(new[] { "Sirius" }, read.Visited);

        store.Save(null);
        await store.Saving;
        Assert.False(File.Exists(path));

        File.WriteAllText(path, "{ broken");
        Assert.Null(new ExpeditionStore(path).Load());
    }

    [Fact]
    public void Store_CarrierRouteSavedWithoutJumps_IsRepairedOnLoad()
    {
        // Saved by v1.0.0, which read every carrier jump as 0
        var path = Path.Combine(_folder.FullName, ExpeditionStore.FileName);
        File.WriteAllText(path, """
            {"Name":"Carrier","Kind":0,"Source":"link","Imported":"2026-12-05T21:00:00Z",
             "Stops":[{"System":"A","Jumps":0,"Bodies":[]},{"System":"B","Jumps":0,"Bodies":[]},{"System":"C","Jumps":0,"Bodies":[]}],
             "Visited":["A"]}
            """);

        var read = new ExpeditionStore(path).Load()!;

        Assert.Equal(new[] { 0, 1, 1 }, read.Stops.Select(s => s.Jumps));
        Assert.Equal(new[] { "A" }, read.Visited);
    }

    [Fact]
    public async Task Client_WaitsWhileSpanshPlots_ThenReturnsTheResult()
    {
        var handler = new Handler(
            () => new HttpResponseMessage(HttpStatusCode.Accepted),
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Riches) });
        var client = new SpanshClient(() => new HttpClient(handler), TimeSpan.Zero);

        var json = await client.GetResultsAsync(Job);

        Assert.Equal(Riches, json);
        Assert.Equal(new[] { SpanshFormat.ResultsApi + Job, SpanshFormat.ResultsApi + Job }, handler.Urls);
    }

    [Fact]
    public async Task Client_ExplainsWhatWentWrong()
    {
        var gone = new SpanshClient(() => new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.NotFound))), TimeSpan.Zero);
        Assert.Contains("no route for this link", (await Assert.ThrowsAsync<SpanshException>(() => gone.GetResultsAsync(Job))).Message);

        var offline = new SpanshClient(() => new HttpClient(new Handler(() => throw new HttpRequestException("no network"))), TimeSpan.Zero);
        Assert.Contains("can't be reached", (await Assert.ThrowsAsync<SpanshException>(() => offline.GetResultsAsync(Job))).Message);

        var busy = new SpanshClient(() => new HttpClient(new Handler(() => new HttpResponseMessage(HttpStatusCode.Accepted))), TimeSpan.Zero);
        Assert.Contains("still plotting", (await Assert.ThrowsAsync<SpanshException>(() => busy.GetResultsAsync(Job))).Message);
    }

    [Fact]
    public void Plugin_RegistersOneServiceForThePage_TheOverlayAndStartup()
    {
        var plugin = new SpanshPlugin();
        var services = new ServiceCollection();
        services.AddSingleton<IPluginHost>(_host);
        plugin.ConfigureServices(services, new FakeContext(_folder.FullName));
        using var provider = services.BuildServiceProvider();

        var service = provider.GetRequiredService<IExpeditionService>();
        Assert.Same(service, Assert.Single(provider.GetServices<IPluginBackgroundService>()));
        Assert.IsType<ExpeditionOverlaySection>(Assert.Single(provider.GetServices<IPluginOverlaySection>()));
        Assert.NotNull(provider.GetRequiredService<ExpeditionViewModel>());
        // The groups' state is kept in the plugin's own settings
        Assert.NotNull(provider.GetRequiredService<IPluginSettings<ExpeditionViewState>>());

        var page = Assert.Single(plugin.GetPages());
        Assert.Equal(("Expedition", typeof(ExpeditionViewModel)), (page.Title, page.ViewModelType));
        Assert.Equal("spansh", plugin.Id);
    }
}
