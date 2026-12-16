using System.Net;
using System.Text.Json;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.ExobiologyRoute;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;
using ED.Assistant.Plugins.ExobiologyRoute.Services;
using ED.Assistant.Plugins.ExobiologyRoute.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using static ED.Assistant.Tests.ExobiologyRoute.BioSamples;
using ED.Assistant.Tests.MarketConnector;

namespace ED.Assistant.Tests.ExobiologyRoute;

/// <summary>Importing a Spansh body search (link or CSV), keeping it, and the HTTP calls behind the link.</summary>
public sealed class BioRouteServiceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-exobiology-");
    private readonly FakeHost _host = new();

    public void Dispose() => _folder.Delete(recursive: true);

    private sealed class FakeHost : IPluginHost
    {
        public event EventHandler? JournalChanged;
        public event EventHandler<PluginJournalBatch>? JournalLinesRead;
        public int LineListeners => JournalLinesRead?.GetInvocationList().Length ?? 0;

        public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult("");

        public void Changed() => JournalChanged?.Invoke(this, EventArgs.Empty);

        /// <summary>One live journal line: a Touchdown on <paramref name="body"/>.</summary>
        public void Touchdown(string body, bool playerControlled = true) => JournalLinesRead?.Invoke(this, new PluginJournalBatch("Journal.log", 0, 1,
            [new PluginJournalEntry("Touchdown", $$"""{"timestamp":"2026-12-07T16:00:00Z","event":"Touchdown","PlayerControlled":{{(playerControlled ? "true" : "false")}},"StarSystem":"Wregoe DD-T b58-6","Body":"{{body}}","BodyID":12,"OnStation":false,"OnPlanet":true}""")]));
    }

    private sealed class MemoryStore(BioRoute? saved = null) : IBioRouteStore
    {
        public BioRoute? Saved { get; private set; } = saved;
        public int Saves { get; private set; }
        public BioRoute? Load() => Saved;
        public void Save(BioRoute? route) { Saved = route; Saves++; }
    }

    /// <summary>Answers the recall and every page request; pages are picked by the request's "page".</summary>
    private sealed class FakeSpansh(string recall, Func<int, int, string>? page = null) : ISpanshBodiesClient
    {
        public List<string> Recalls { get; } = [];
        public List<(int Page, int Size)> Pages { get; } = [];
        public Exception? Fail { get; init; }

        public Task<byte[]> RecallAsync(string reference, CancellationToken cancellationToken = default)
        {
            if (Fail is not null)
                throw Fail;
            lock (Recalls)
                Recalls.Add(reference);
            return Task.FromResult(Utf8(recall));
        }

        public Task<byte[]> SearchAsync(string request, CancellationToken cancellationToken = default)
        {
            var root = JsonDocument.Parse(request).RootElement;
            var at = (root.GetProperty("page").GetInt32(), root.GetProperty("size").GetInt32());
            lock (Pages)
                Pages.Add(at);
            return Task.FromResult(Utf8(page?.Invoke(at.Item1, at.Item2) ?? Page(0)));
        }
    }

    private sealed class Handler(params Func<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Body)> Requests { get; } = [];
        private int _next;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.Method, request.RequestUri!.ToString(), body));
            return replies[Math.Min(_next++, replies.Length - 1)]();
        }
    }

    private sealed class FakeContext(string folder) : IPluginContext
    {
        public string PluginDirectory => folder;
        public string DataDirectory => folder;
        public string DatabasePath => Path.Combine(folder, "app.db");
        public IPluginSettings<T> GetSettings<T>() where T : class, new() => new MemorySettings<T>(new T());
    }

    private static string Bodies(int from, int count, Func<int, bool>? collected = null) =>
        string.Join(",", Enumerable.Range(from, count).Select(i => Body($"Sys {i}", $"Sys {i} A 1", 2, collected?.Invoke(i) ?? false)));

    [Fact]
    public async Task SmallSearch_ComesWholeWithTheRecall()
    {
        var store = new MemoryStore();
        var spansh = new FakeSpansh(Recall(2, Collected, NotCollected));
        var service = new BioRouteService(store, spansh, _host);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        var result = await service.ImportLinkAsync(Link);

        Assert.True(result.IsSuccess);
        Assert.Equal("Imported 2 planets in 2 systems. 1 not sampled yet.", result.Message);
        Assert.Equal(new[] { Reference }, spansh.Recalls);
        Assert.Empty(spansh.Pages);
        Assert.Same(service.Current, store.Saved);
        Assert.Equal(1, changes);

        var route = service.Current!;
        Assert.True(route.KnowsCollected);
        Assert.Equal(Link, route.Source);
        Assert.Equal(new[] { "Wregoe FY-S b58-4 C 1", "Wregoe DD-T b58-6 A 1" }, route.Planets.Select(p => p.Body));
        Assert.Equal(new[] { true, false }, route.Planets.Select(p => p.IsCollected));
    }

    [Fact]
    public async Task LargerSearch_FetchesItsPagesInLargeChunks_InOrder()
    {
        // 1,200 matches: three pages of 500, joined in page order whatever order they arrive in
        var spansh = new FakeSpansh(Recall(1200, Bodies(0, 10)), (page, size) => Page(1200, Bodies(page * size, Math.Min(size, 1200 - page * size), i => i % 3 == 0)));
        var service = new BioRouteService(new MemoryStore(), spansh, _host);

        var result = await service.ImportLinkAsync(Link);

        Assert.True(result.IsSuccess, result.Message);
        Assert.Equal(new[] { (0, 500), (1, 500), (2, 500) }, spansh.Pages.Order());
        var planets = service.Current!.Planets;
        Assert.Equal(1200, planets.Count);
        Assert.Equal(Enumerable.Range(0, 1200).Select(i => $"Sys {i} A 1"), planets.Select(p => p.Body));
        Assert.Equal(400, service.Current.CollectedCount);
        Assert.DoesNotContain("only the first", result.Message);
    }

    [Fact]
    public async Task HugeSearch_StopsAtTheLimit_AndSaysSo()
    {
        var spansh = new FakeSpansh(Recall(10000, Bodies(0, 10)), (page, size) => Page(10000, Bodies(page * size, size)));
        var service = new BioRouteService(new MemoryStore(), spansh, _host);

        var result = await service.ImportLinkAsync(Link);

        Assert.Equal(BioRouteService.MaxPlanets, service.Current!.Planets.Count);
        Assert.Equal(BioRouteService.MaxPlanets / BioRouteService.PageSize, spansh.Pages.Count);
        Assert.Contains("Spansh found 10,000+", result.Message);
        Assert.Contains("only the first 2,000", result.Message);
    }

    [Fact]
    public async Task BodiesRepeatedAcrossPages_AreListedOnce()
    {
        // Spansh's data moved between two requests: page 1 starts with the last body of page 0
        var spansh = new FakeSpansh(Recall(600, Bodies(0, 10)), (page, _) => page == 0 ? Page(600, Bodies(0, 500)) : Page(600, Bodies(499, 101)));
        var service = new BioRouteService(new MemoryStore(), spansh, _host);

        await service.ImportLinkAsync(Link);

        Assert.Equal(600, service.Current!.Planets.Count);
        Assert.Equal(600, service.Current.Planets.Select(p => p.Body).Distinct().Count());
    }

    [Theory]
    [InlineData("https://spansh.co.uk/riches/results/9B0B4F4E-6F2B-11EF-9B3A-6B3F1D2A0C11", "body search")]
    [InlineData("", "body search")]
    public async Task NotABodySearchLink_IsRefused_BeforeAnyRequest(string link, string message)
    {
        var spansh = new FakeSpansh(Recall(1, NotCollected));
        var service = new BioRouteService(new MemoryStore(), spansh, _host);

        var result = await service.ImportLinkAsync(link);

        Assert.False(result.IsSuccess);
        Assert.Contains(message, result.Message);
        Assert.Empty(spansh.Recalls);
        Assert.Null(service.Current);
    }

    [Fact]
    public async Task SpanshErrors_KeepTheRouteWeHave()
    {
        var old = new BioRoute("old", "link", DateTime.UtcNow, [new BioPlanet("A", "A 1", 1, false)], true);
        var service = new BioRouteService(new MemoryStore(old), new FakeSpansh("") { Fail = new SpanshBodiesException("Spansh can't be reached.") }, _host);

        var result = await service.ImportLinkAsync(Link);

        Assert.Equal(new BioImportResult(false, "Spansh can't be reached."), result);
        Assert.Same(old, service.Current);
    }

    [Fact]
    public async Task EmptySearch_IsAnError()
    {
        var service = new BioRouteService(new MemoryStore(), new FakeSpansh(Recall(0)), _host);

        var result = await service.ImportLinkAsync(Link);

        Assert.False(result.IsSuccess);
        Assert.Contains("no planets", result.Message);
        Assert.Null(service.Current);
    }

    [Fact]
    public async Task Csv_WithGenuses_KnowsTheSampledPlanets()
    {
        var path = Path.Combine(_folder.FullName, "bio.csv");
        await File.WriteAllTextAsync(path, "System Name,Name,Biological Signals,Genuses\nA,A 1,2,Bacterial\nB,B 1,3,\n");
        var service = new BioRouteService(new MemoryStore(), new FakeSpansh(""), _host);

        var result = await service.ImportFileAsync(path);

        Assert.Equal("Imported 2 planets in 2 systems. 1 not sampled yet.", result.Message);
        Assert.Equal(("bio", true, 1), (service.Current!.Name, service.Current.KnowsCollected, service.Current.CollectedCount));
    }

    [Fact]
    public async Task Csv_WithoutGenuses_SaysSampledPlanetsCantBeExcluded()
    {
        var path = Path.Combine(_folder.FullName, "export.csv");
        await File.WriteAllTextAsync(path, "\"System Name\",\"Name\",\"Type\"\r\n\"A\",\"A 1\",\"Planet\"\r\n");
        var service = new BioRouteService(new MemoryStore(), new FakeSpansh(""), _host);

        var result = await service.ImportFileAsync(path);

        Assert.True(result.IsSuccess);
        Assert.StartsWith("Imported 1 planet in 1 system.", result.Message);
        Assert.Contains("no \"Genuses\" column", result.Message);
        Assert.False(service.Current!.KnowsCollected);
    }

    [Fact]
    public async Task Csv_Errors()
    {
        var service = new BioRouteService(new MemoryStore(), new FakeSpansh(""), _host);
        Assert.Contains("doesn't exist", (await service.ImportFileAsync(Path.Combine(_folder.FullName, "missing.csv"))).Message);

        var path = Path.Combine(_folder.FullName, "wrong.csv");
        await File.WriteAllTextAsync(path, "a,b\n1,2\n");
        var result = await service.ImportFileAsync(path);
        Assert.False(result.IsSuccess);
        Assert.Null(service.Current);
    }

    [Fact]
    public async Task Clear_ForgetsTheRoute_Once()
    {
        var store = new MemoryStore();
        var service = new BioRouteService(store, new FakeSpansh(Recall(1, NotCollected)), _host);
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
    public async Task Store_KeepsTheRouteBetweenRuns()
    {
        var path = Path.Combine(_folder.FullName, BioRouteStore.FileName);
        var store = new BioRouteStore(path);
        var route = new BioRoute("Body search", Link, new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc),
            [new BioPlanet("A", "A 1", 2, true), new BioPlanet("B", "B 1", 3, false)], knowsCollected: true, visited: ["B 1"]);

        store.Save(route);
        await store.Saving;

        var loaded = new BioRouteStore(path).Load()!;
        Assert.Equal((route.Name, route.Source, route.Imported, true), (loaded.Name, loaded.Source, loaded.Imported, loaded.KnowsCollected));
        Assert.Equal(route.Planets, loaded.Planets);
        Assert.Equal(new[] { "B 1" }, loaded.Visited);

        store.Save(null);
        await store.Saving;
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Store_BrokenFile_IsNoRoute()
    {
        var path = Path.Combine(_folder.FullName, BioRouteStore.FileName);
        File.WriteAllText(path, "{broken");

        Assert.Null(new BioRouteStore(path).Load());
    }

    [Fact]
    public void Store_FileOfVersion1_0_LoadsWithNothingVisited()
    {
        var path = Path.Combine(_folder.FullName, BioRouteStore.FileName);
        File.WriteAllText(path, """{"Name":"r","Source":"s","Imported":"2026-12-07T00:00:00Z","KnowsCollected":true,"Planets":[{"System":"A","Body":"A 1","BiologicalSignals":2,"IsCollected":false}]}""");

        var route = new BioRouteStore(path).Load()!;

        Assert.Single(route.Planets);
        Assert.Empty(route.Visited);
    }

    [Fact]
    public async Task SetVisited_MovesAPlanet_AndSavesIt()
    {
        var store = new MemoryStore();
        var service = new BioRouteService(store, new FakeSpansh(Recall(2, Collected, NotCollected)), _host);
        await service.ImportLinkAsync(Link);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        service.SetVisited("wregoe dd-t b58-6 a 1", true);
        service.SetVisited("Wregoe DD-T b58-6 A 1", true);
        service.SetVisited("Not on the route 1", true);

        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 1" }, service.Current!.Visited);
        Assert.Same(service.Current, store.Saved);
        Assert.Equal(1, changes);

        service.SetVisited("Wregoe DD-T b58-6 A 1", false);
        Assert.Empty(service.Current.Visited);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task SetVisited_MovesSeveralPlanets_WithOneChangeAndOneSave()
    {
        var store = new MemoryStore();
        var service = new BioRouteService(store, new FakeSpansh(Recall(2, Collected, NotCollected)), _host);
        await service.ImportLinkAsync(Link);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        service.SetVisited(["wregoe dd-t b58-6 a 1", "Not on the route 1", "Wregoe FY-S b58-4 C 1"], true);

        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 1", "Wregoe FY-S b58-4 C 1" }, service.Current!.Visited);
        Assert.Same(service.Current, store.Saved);
        Assert.Equal(1, changes);

        // Nothing to change: no new route, nothing said
        var route = service.Current;
        service.SetVisited(["Wregoe DD-T b58-6 A 1", "Wregoe FY-S b58-4 C 1"], true);
        service.SetVisited(["Not on the route 1"], false);
        service.SetVisited([], false);
        Assert.Same(route, service.Current);
        Assert.Equal(1, changes);

        service.SetVisited(["Wregoe FY-S b58-4 C 1", "WREGOE DD-T B58-6 A 1"], false);
        Assert.Empty(service.Current.Visited);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task LandingOnAPlanetOfTheRoute_MarksItVisited()
    {
        var service = new BioRouteService(new MemoryStore(), new FakeSpansh(Recall(2, Collected, NotCollected)), _host);
        await service.ImportLinkAsync(Link);

        _host.Touchdown("Wregoe DD-T b58-6 A 2");
        _host.Touchdown("Wregoe FY-S b58-4 C 1", playerControlled: false);
        Assert.Empty(service.Current!.Visited);

        _host.Touchdown("Wregoe DD-T b58-6 A 1");
        Assert.Equal(new[] { "Wregoe DD-T b58-6 A 1" }, service.Current.Visited);
    }

    [Fact]
    public void Landing_WithoutARoute_DoesNothing_AndDispose_StopsListening()
    {
        var service = new BioRouteService(new MemoryStore(), new FakeSpansh(""), _host);
        var changes = 0;
        service.Changed += (_, _) => changes++;

        _host.Touchdown("Wregoe DD-T b58-6 A 1");
        service.Land(null);
        Assert.Equal(0, changes);

        service.Dispose();
        Assert.Equal(0, _host.LineListeners);
    }

    [Fact]
    public void Route_KeepsVisitedPlanetsOfItsOwn_OnceEach_InOrder()
    {
        var route = new BioRoute("r", "s", DateTime.UtcNow,
            [new BioPlanet("A", "A 1", 2, false), new BioPlanet("A", "A 2", 1, false), new BioPlanet("B", "B 1", 1, true)],
            knowsCollected: true, visited: ["B 1", "x 9", "b 1", "A 2"]);

        Assert.Equal(new[] { "B 1", "A 2" }, route.Visited);
        Assert.True(route.IsVisited("a 2"));
        Assert.Same(route, route.WithVisited("A 2"));
        Assert.Same(route, route.WithVisited("x 9"));

        var more = route.WithVisited("a 1");
        Assert.Equal(new[] { "B 1", "A 2", "A 1" }, more.Visited);
        Assert.Same(route.Planets, more.Planets);
        Assert.Equal(new[] { "A 2", "A 1" }, more.WithVisited("B 1", false).Visited);
    }

    [Fact]
    public void Route_MarksSeveralPlanetsAtOnce_InTheirOrder_SkippingWhatDoesNotChange()
    {
        var route = new BioRoute("r", "s", DateTime.UtcNow,
            [new BioPlanet("A", "A 1", 2, false), new BioPlanet("A", "A 2", 1, false), new BioPlanet("A", "A 3", 1, false), new BioPlanet("B", "B 1", 1, true)],
            knowsCollected: true, visited: ["A 2"]);

        // Visited already, not on the route, given twice: each of the others once, after those visited before, in the route's spelling
        var all = route.WithVisited(["a 3", "A 2", "x 9", "A 1", "a 1"], true);
        Assert.Equal(new[] { "A 2", "A 3", "A 1" }, all.Visited);
        Assert.Same(route.Planets, all.Planets);
        Assert.Equal(("r", "s", route.Imported, true), (all.Name, all.Source, all.Imported, all.KnowsCollected));
        Assert.False(all.IsVisited("B 1"));

        Assert.Equal(new[] { "A 3" }, all.WithVisited(["a 1", "A 2", "B 1", "x 9"], false).Visited);

        Assert.Same(all, all.WithVisited(["A 1", "A 2", "x 9"], true));
        Assert.Same(all, all.WithVisited(["B 1", "x 9"], false));
        Assert.Same(all, all.WithVisited([], true));
        Assert.Same(all, all.WithVisited([], false));
    }

    [Fact]
    public async Task Client_RecallsTheSearch_ThenPostsItsPages()
    {
        var handler = new Handler(
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Recall(1, NotCollected)) },
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Page(1, NotCollected)) });
        var client = new SpanshBodiesClient(() => new HttpClient(handler));

        await client.RecallAsync(Reference);
        await client.SearchAsync("""{"page":2,"size":500}""");

        Assert.Equal((HttpMethod.Get, "https://spansh.co.uk/api/bodies/search/recall/" + Reference, (string?)null), handler.Requests[0]);
        Assert.Equal((HttpMethod.Post, "https://spansh.co.uk/api/bodies/search", (string?)"""{"page":2,"size":500}"""), handler.Requests[1]);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "no body search")]
    [InlineData(HttpStatusCode.BadRequest, "refused")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task Client_Errors_AreSaidPlainly(HttpStatusCode status, string message)
    {
        var client = new SpanshBodiesClient(() => new HttpClient(new Handler(() => new HttpResponseMessage(status))));

        var error = await Assert.ThrowsAsync<SpanshBodiesException>(() => client.RecallAsync(Reference));

        Assert.Contains(message, error.Message);
    }

    [Fact]
    public async Task Client_Offline_IsASpanshError()
    {
        var client = new SpanshBodiesClient(() => new HttpClient(new Handler(() => throw new HttpRequestException("offline"))));

        Assert.Contains("can't be reached", (await Assert.ThrowsAsync<SpanshBodiesException>(() => client.SearchAsync("{}"))).Message);
    }

    [Fact]
    public void Plugin_RegistersThePage_AndOneServiceForThePageAndStartup()
    {
        var plugin = new ExobiologyRoutePlugin();
        var services = new ServiceCollection();
        services.AddSingleton<IPluginHost>(_host);
        plugin.ConfigureServices(services, new FakeContext(_folder.FullName));
        using var provider = services.BuildServiceProvider();

        // One service for the page and for startup, so landings are marked with the page closed
        var service = Assert.IsType<BioRouteService>(provider.GetRequiredService<IBioRouteService>());
        Assert.Same(service, Assert.Single(provider.GetServices<IPluginBackgroundService>()));
        Assert.NotNull(provider.GetRequiredService<ExobiologyRouteViewModel>());
        // The groups' state is kept in the plugin's own settings
        Assert.NotNull(provider.GetRequiredService<IPluginSettings<ExobiologyRouteViewState>>());
        Assert.Equal(1, _host.LineListeners);

        var page = Assert.Single(plugin.GetPages());
        Assert.Equal(("Exobiology route", typeof(ExobiologyRouteViewModel), PluginPageGroups.Exploration), (page.Title, page.ViewModelType, page.Group));
        Assert.Equal(("exobiology-route", "Exobiology route"), (plugin.Id, plugin.Name));
    }
}
