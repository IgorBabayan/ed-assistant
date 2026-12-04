using System.Text.Json.Nodes;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Frontier;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>A clock the test moves by hand.</summary>
internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Answers each request with the next reply and records what was asked.</summary>
internal sealed class RecordingHandler(params Func<HttpRequestMessage, HttpResponseMessage>[] replies) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string? Body)> Requests { get; } = [];
    private int _next;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));
        var reply = replies[Math.Min(_next++, replies.Length - 1)];
        return reply(request);
    }

    public static HttpResponseMessage Json(string json, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(System.Net.HttpStatusCode status) => new(status) { Content = new StringContent("") };
}

internal sealed class MemoryTokenStore(FrontierTokens? saved = null) : IFrontierTokenStore
{
    public FrontierTokens? Saved { get; private set; } = saved;
    public int Deletes { get; private set; }
    public FrontierTokens? Load() => Saved;
    public void Save(FrontierTokens tokens) => Saved = tokens;
    public void Delete() { Saved = null; Deletes++; }
}

internal sealed class MemorySettings<T>(T value) : IPluginSettings<T> where T : class, new()
{
    public T Current { get; private set; } = value;
    public event EventHandler<T>? Changed;

    public Task SaveAsync(T value, CancellationToken cancellationToken = default)
    {
        Current = value;
        Changed?.Invoke(this, value);
        return Task.CompletedTask;
    }
}

/// <summary>A signed-in (or not) account whose token never needs refreshing.</summary>
internal sealed class FakeSession(bool signedIn = true, string? commander = null) : IFrontierSession
{
    public bool IsSignedIn { get; set; } = signedIn;
    public string? Commander { get; private set; } = commander;
    public int SignIns { get; private set; }
    public FrontierAuthException? SignInError { get; set; }
    public event EventHandler? Changed;

    public Task SignInAsync(CancellationToken cancellationToken = default)
    {
        SignIns++;
        if (SignInError is not null)
            throw SignInError;
        IsSignedIn = true;
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }

    public void SignOut()
    {
        IsSignedIn = false;
        Commander = null;
    }

    public Task<string?> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        Task.FromResult(IsSignedIn ? "token" : null);

    public void SetCommander(string commander) => Commander = commander;
}

/// <summary>CAPI answering from a script per endpoint; each call takes the next answer (the last one repeats).</summary>
internal sealed class FakeCapi : ICapiClient
{
    private readonly Dictionary<string, Queue<Func<JsonObject?>>> _answers = new();
    public List<(Galaxy Galaxy, string Endpoint)> Calls { get; } = [];

    public FakeCapi Answer(string endpoint, params string[] json)
    {
        _answers[endpoint] = new Queue<Func<JsonObject?>>(json.Select(j => (Func<JsonObject?>)(() => JsonNode.Parse(j)!.AsObject())));
        return this;
    }

    public FakeCapi Fail(string endpoint, Exception error)
    {
        _answers[endpoint] = new Queue<Func<JsonObject?>>([() => throw error]);
        return this;
    }

    public Task<JsonObject?> GetAsync(Galaxy galaxy, string endpoint, CancellationToken cancellationToken = default)
    {
        Calls.Add((galaxy, endpoint));
        if (!_answers.TryGetValue(endpoint, out var queue) || queue.Count == 0)
            return Task.FromResult<JsonObject?>(null);
        var next = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        return Task.FromResult(next());
    }
}

internal sealed class RecordingEddn(EddnResult result = EddnResult.Sent) : IEddnSender
{
    public List<JsonObject> Sent { get; } = [];

    public Task<EddnResult> SendAsync(JsonObject message, CancellationToken cancellationToken = default)
    {
        Sent.Add(message);
        return Task.FromResult(result);
    }

    public JsonObject Schema(string schema) => Sent.Single(m => (string?)m["$schemaRef"] == schema);
}

internal sealed class FakeJournalHost : IPluginHost
{
    public event EventHandler? JournalChanged;
    public event EventHandler<PluginJournalBatch>? JournalLinesRead;
    public int LineListeners => JournalLinesRead?.GetInvocationList().Length ?? 0;

    public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult("");

    public void Lines(params string[] lines)
    {
        var entries = lines.Select(line =>
            new PluginJournalEntry((string)JsonNode.Parse(line)!["event"]!, line)).ToArray();
        JournalLinesRead?.Invoke(this, new PluginJournalBatch("Journal.log", 0, 1, entries));
        JournalChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>CAPI answers of one station, as Frontier sends them (lists as objects keyed by id, floats where ints belong).</summary>
internal static class CapiSamples
{
    public const long MarketId = 3228012288;

    public const string Market = """
        {"id":3228012288,"name":"Jameson Memorial","outpostType":"starport",
         "economies":{"1":{"name":"Industrial","proportion":0.2},"0":{"name":"HighTech","proportion":0.8}},
         "prohibited":{"128049212":"Imperial Slaves","128049670":"Battle Weapons"},
         "commodities":[
          {"id":1,"name":"Gold","legality":"","buyPrice":9000,"sellPrice":8800,"meanPrice":9400,"demandBracket":0,"stockBracket":2,"stock":1200.0,"demand":1,"statusFlags":[],"categoryname":"Metals"},
          {"id":2,"name":"Drones","legality":"","buyPrice":101,"sellPrice":101,"meanPrice":101,"demandBracket":"","stockBracket":3,"stock":100,"demand":0,"statusFlags":[],"categoryname":"NonMarketable"},
          {"id":3,"name":"BattleWeapons","legality":"Prohibited","buyPrice":0,"sellPrice":0,"meanPrice":7000,"demandBracket":0,"stockBracket":0,"stock":0,"demand":0,"statusFlags":[],"categoryname":"Weapons"},
          {"id":4,"name":"Beer","legality":"","buyPrice":0,"sellPrice":300,"meanPrice":250,"demandBracket":3,"stockBracket":"","stock":0,"demand":5000,"statusFlags":["Rare"],"categoryname":"Foods"}
         ]}
        """;

    public const string Shipyard = """
        {"id":3228012288,"name":"Jameson Memorial",
         "modules":{
          "128049250":{"id":128049250,"category":"weapon","name":"Hpt_PulseLaser_Fixed_Small","cost":2200,"sku":null},
          "128064338":{"id":128064338,"category":"module","name":"Int_CargoRack_Size1_Class1","cost":1000,"sku":null},
          "128049290":{"id":128049290,"category":"module","name":"Federation_Corvette_Armour_Grade1","cost":0,"sku":null},
          "128066541":{"id":128066541,"category":"module","name":"Int_PlanetApproachSuite","cost":500,"sku":null},
          "128066542":{"id":128066542,"category":"weapon","name":"Hpt_PulseLaser_Fixed_Small_Preorder","cost":1,"sku":"ELITE_SPECIFIC_V_POWER_100"},
          "128066543":{"id":128066543,"category":"decal","name":"Decal_Explorer","cost":0,"sku":null},
          "128049549":{"id":128049549,"category":"module","name":"Int_DockingComputer_Standard","cost":4500,"sku":"ELITE_HORIZONS_V_PLANETARY_LANDINGS"}},
         "ships":{
          "shipyard_list":{"SideWinder":{"id":128049249,"name":"SideWinder","basevalue":32000,"sku":""},"Anaconda":{"id":128049363,"name":"Anaconda","basevalue":146969450,"sku":""}},
          "unavailable_list":[{"id":128049333,"name":"Type9","basevalue":76555842,"sku":""}]}}
        """;

    public static string Profile(string commander = "Jameson") => $$$"""
        {"commander":{"id":1,"name":"{{{commander}}}","docked":true},
         "lastSystem":{"name":"Shinrarta Dezhra"},"lastStarport":{"id":3228012288,"name":"Jameson Memorial"}}
        """;

    /// <summary>The same station data, but of the station docked at before.</summary>
    public const string PreviousMarket = """{"id":128000000,"name":"Elsewhere","commodities":[]}""";
}
