using System.Net;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.TradeRoute;
using ED.Assistant.Plugins.TradeRoute.Routes;
using ED.Assistant.Plugins.TradeRoute.Services;
using ED.Assistant.Plugins.TradeRoute.ViewModels;
using ED.Assistant.Tests.MarketConnector;
using Microsoft.Extensions.DependencyInjection;
using static ED.Assistant.Tests.TradeRoute.MilkRunSamples;

namespace ED.Assistant.Tests.TradeRoute;

/// <summary>Importing a Spansh milk run from its link, keeping it between runs, and the HTTP call behind it.</summary>
public sealed class TradeRouteServiceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-trade-route-");

    public void Dispose() => _folder.Delete(recursive: true);

    private sealed class MemoryStore(MilkRun? saved = null) : ITradeRouteStore
    {
        public MilkRun? Saved { get; private set; } = saved;
        public int Saves { get; private set; }
        public MilkRun? Load() => Saved;
        public void Save(MilkRun? route) { Saved = route; Saves++; }
    }

    /// <summary>Answers each request with the next reply, the last one over and over.</summary>
    private sealed class FakeSpansh(params SpanshResultsReply[] replies) : ISpanshResultsClient
    {
        public List<string> Jobs { get; } = [];
        public Exception? Fail { get; init; }

        public Task<SpanshResultsReply> GetAsync(string job, CancellationToken cancellationToken = default)
        {
            if (Fail is not null)
                throw Fail;
            Jobs.Add(job);
            return Task.FromResult(replies[Math.Min(Jobs.Count - 1, replies.Length - 1)]);
        }
    }

    private sealed class Handler(params Func<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url)> Requests { get; } = [];
        private int _next;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method, request.RequestUri!.ToString()));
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

    private static SpanshResultsReply Done(string json = Results) => new(false, Utf8(json));

    private static SpanshResultsReply Running() => new(true, Utf8(Queued));

    private readonly List<TimeSpan> _waits = [];

    private TradeRouteService Create(ITradeRouteStore store, ISpanshResultsClient spansh) =>
        new(store, spansh, (wait, _) => { _waits.Add(wait); return Task.CompletedTask; });

    [Fact]
    public async Task Link_ImportsTheLoops_SavesThem_AndSaysSo()
    {
        var store = new MemoryStore();
        var spansh = new FakeSpansh(Done());
        var service = Create(store, spansh);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        var result = await service.ImportLinkAsync(Link);

        Assert.True(result.IsSuccess);
        Assert.Equal("Imported 2 loops. The best makes 18,306 Cr per tonne a lap.", result.Message);
        Assert.Equal(new[] { Job }, spansh.Jobs);
        Assert.Empty(_waits);
        Assert.Equal(1, changes);

        var route = Assert.IsType<MilkRun>(service.Current);
        Assert.Same(route, store.Saved);
        Assert.Equal(("Milk run · 2 loops", Link, 2), (route.Name, route.Source, route.Loops.Count));
    }

    [Fact]
    public async Task JustStartedSearch_IsAskedAgain_UntilSpanshHasIt()
    {
        var spansh = new FakeSpansh(Running(), Running(), Done());
        var service = Create(new MemoryStore(), spansh);

        var result = await service.ImportLinkAsync(Link);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, spansh.Jobs.Count);
        Assert.Equal(new[] { TradeRouteService.PollDelay, TradeRouteService.PollDelay }, _waits);
    }

    [Fact]
    public async Task SearchThatNeverEnds_GivesUp_KeepingTheRouteShown()
    {
        var store = new MemoryStore();
        var spansh = new FakeSpansh(Done());
        var service = Create(store, spansh);
        await service.ImportLinkAsync(Link);
        var shown = service.Current;

        var result = await Create(store, new FakeSpansh(Running())).ImportLinkAsync(Link);

        Assert.False(result.IsSuccess);
        Assert.Contains("still working", result.Message);
        Assert.Equal(TradeRouteService.MaxPolls - 1, _waits.Count);
        Assert.Same(shown, store.Saved);
    }

    [Theory]
    [InlineData("https://spansh.co.uk/bodies/search/4A29B3C4-1111-2222-3333-444455556666/1", "milk run results page")]
    [InlineData("hello", "milk run results page")]
    public async Task NoMilkRunLink_AsksNothing(string link, string message)
    {
        var spansh = new FakeSpansh(Done());

        var result = await Create(new MemoryStore(), spansh).ImportLinkAsync(link);

        Assert.False(result.IsSuccess);
        Assert.Contains(message, result.Message);
        Assert.Empty(spansh.Jobs);
    }

    [Fact]
    public async Task NoLoops_IsSaid_AndNothingIsKept()
    {
        var store = new MemoryStore();

        var result = await Create(store, new FakeSpansh(Done("""{"state":"completed","status":"ok","result":{"loops":[]}}"""))).ImportLinkAsync(Link);

        Assert.False(result.IsSuccess);
        Assert.Contains("no loops", result.Message);
        Assert.Equal(0, store.Saves);
    }

    [Fact]
    public async Task SpanshErrors_AreTheMessage()
    {
        var service = Create(new MemoryStore(), new FakeSpansh { Fail = new SpanshResultsException("Spansh can't be reached.") });

        var result = await service.ImportLinkAsync(Link);

        Assert.Equal(new TradeImportResult(false, "Spansh can't be reached."), result);
    }

    [Fact]
    public async Task Clear_ForgetsTheRoute_Once()
    {
        var store = new MemoryStore();
        var service = Create(store, new FakeSpansh(Done()));
        await service.ImportLinkAsync(Link);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        service.Clear();
        service.Clear();

        Assert.Null(service.Current);
        Assert.Null(store.Saved);
        Assert.Equal(1, changes);
    }

    [Fact]
    public async Task Store_KeepsTheRoute_BetweenRuns()
    {
        var path = Path.Combine(_folder.FullName, TradeRouteStore.FileName);
        var store = new TradeRouteStore(path);
        var service = Create(store, new FakeSpansh(Done()));
        await service.ImportLinkAsync(Link);
        await store.Saving;

        var loaded = new TradeRouteStore(path).Load();

        Assert.NotNull(loaded);
        Assert.Equal(service.Current!.Name, loaded.Name);
        Assert.Equal(service.Current.Loops.SelectMany(l => l.Hops), loaded.Loops.SelectMany(l => l.Hops));
        Assert.Equal(service.Current.Loops.Select(l => (l.Profit, l.AverageProfit, l.TotalDistance)),
            loaded.Loops.Select(l => (l.Profit, l.AverageProfit, l.TotalDistance)));

        // Cleared: the file goes
        store.Save(null);
        await store.Saving;
        Assert.False(File.Exists(path));
        Assert.Null(new TradeRouteStore(path).Load());
    }

    [Fact]
    public void Store_BrokenFile_LosesOnlyTheRoute()
    {
        var path = Path.Combine(_folder.FullName, TradeRouteStore.FileName);
        File.WriteAllText(path, "{ broken");

        Assert.Null(new TradeRouteStore(path).Load());
    }

    [Fact]
    public async Task Client_GetsTheJobsResults()
    {
        var handler = new Handler(() => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Results) });
        var client = new SpanshResultsClient(() => new HttpClient(handler));

        var reply = await client.GetAsync(Job);

        Assert.False(reply.IsPending);
        Assert.Equal(Results, System.Text.Encoding.UTF8.GetString(reply.Json));
        Assert.Equal((HttpMethod.Get, "https://spansh.co.uk/api/results/" + Job), Assert.Single(handler.Requests));
    }

    [Fact]
    public async Task Client_Accepted_IsPending()
    {
        var client = new SpanshResultsClient(() => new HttpClient(new Handler(() =>
            new HttpResponseMessage(HttpStatusCode.Accepted) { Content = new StringContent(Queued) })));

        Assert.True((await client.GetAsync(Job)).IsPending);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "no milk run")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task Client_Errors_AreSaidPlainly(HttpStatusCode status, string message)
    {
        var client = new SpanshResultsClient(() => new HttpClient(new Handler(() => new HttpResponseMessage(status))));

        var error = await Assert.ThrowsAsync<SpanshResultsException>(() => client.GetAsync(Job));

        Assert.Contains(message, error.Message);
    }

    [Fact]
    public async Task Client_Offline_IsASpanshError()
    {
        var client = new SpanshResultsClient(() => new HttpClient(new Handler(() => throw new HttpRequestException("offline"))));

        Assert.Contains("can't be reached", (await Assert.ThrowsAsync<SpanshResultsException>(() => client.GetAsync(Job))).Message);
    }

    [Fact]
    public void Plugin_RegistersThePage_UnderActivities()
    {
        var plugin = new TradeRoutePlugin();
        var services = new ServiceCollection();
        plugin.ConfigureServices(services, new FakeContext(_folder.FullName));
        using var provider = services.BuildServiceProvider();

        Assert.IsType<TradeRouteService>(provider.GetRequiredService<ITradeRouteService>());
        Assert.NotNull(provider.GetRequiredService<TradeRouteViewModel>());
        // The open loops are kept in the plugin's own settings
        Assert.NotNull(provider.GetRequiredService<IPluginSettings<TradeRouteViewState>>());
        // Nothing to run at startup: the page reads the kept route when it is opened
        Assert.Empty(provider.GetServices<IPluginBackgroundService>());

        var page = Assert.Single(plugin.GetPages());
        Assert.Equal(("Trade route", typeof(TradeRouteViewModel), PluginPageGroups.Activities), (page.Title, page.ViewModelType, page.Group));
        Assert.Equal(("trade-route", "Trade route"), (plugin.Id, plugin.Name));
    }
}
