using System.Net;
using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Frontier;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>The HTTP side: Frontier's Companion API and the EDDN upload.</summary>
public sealed class CapiAndEddnClientTests
{
    private sealed class CountingSession(params string[] tokens) : IFrontierSession
    {
        private int _next;
        public List<bool> Forced { get; } = [];
        public bool IsSignedIn => tokens.Length > 0;
        public string? Commander => null;
        public event EventHandler? Changed { add { } remove { } }
        public Task SignInAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void SignOut() { }
        public void SetCommander(string commander) { }

        public Task<string?> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
        {
            Forced.Add(forceRefresh);
            return Task.FromResult(tokens.Length == 0 ? null : tokens[Math.Min(_next++, tokens.Length - 1)]);
        }
    }

    [Theory]
    [InlineData(Galaxy.Live, "https://companion.orerve.net/market")]
    [InlineData(Galaxy.Legacy, "https://legacy-companion.orerve.net/market")]
    public async Task Capi_SendsTheBearerToken_ToTheGalaxysHost(Galaxy galaxy, string url)
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Json("""{"id":1}"""));
        var capi = new CapiClient(new CountingSession("access-1"), new HttpClient(handler));

        var data = await capi.GetAsync(galaxy, CapiClient.Market);

        Assert.Equal(1L, (long?)data?["id"]);
        var request = Assert.Single(handler.Requests).Request;
        Assert.Equal(url, request.RequestUri!.ToString());
        Assert.Equal("Bearer access-1", request.Headers.Authorization?.ToString());
    }

    [Fact]
    public async Task Capi_Unauthorized_RefreshesOnce_AndRetries()
    {
        var handler = new RecordingHandler(
            _ => RecordingHandler.Status(HttpStatusCode.Unauthorized),
            _ => RecordingHandler.Json("""{"id":2}"""));
        var session = new CountingSession("old", "new");

        var data = await new CapiClient(session, new HttpClient(handler)).GetAsync(Galaxy.Live, CapiClient.Profile);

        Assert.Equal(2L, (long?)data?["id"]);
        Assert.Equal([false, true], session.Forced);
        Assert.Equal("Bearer new", handler.Requests[1].Request.Headers.Authorization?.ToString());
    }

    [Fact]
    public async Task Capi_UnauthorizedTwice_IsAnError()
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Status(HttpStatusCode.Unauthorized));

        await Assert.ThrowsAsync<CapiException>(() =>
            new CapiClient(new CountingSession("a", "b"), new HttpClient(handler)).GetAsync(Galaxy.Live, CapiClient.Market));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{}")]
    [InlineData(HttpStatusCode.OK, "not json")]
    [InlineData(HttpStatusCode.OK, "[]")]
    public async Task Capi_BadAnswers_AreCapiErrors(HttpStatusCode status, string body)
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Json(body, status));

        await Assert.ThrowsAsync<CapiException>(() =>
            new CapiClient(new CountingSession("a"), new HttpClient(handler)).GetAsync(Galaxy.Live, CapiClient.Market));
    }

    [Fact]
    public async Task Capi_SignedOut_AsksNothing()
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Json("{}"));

        Assert.Null(await new CapiClient(new CountingSession(), new HttpClient(handler)).GetAsync(Galaxy.Live, CapiClient.Market));
        Assert.Empty(handler.Requests);
    }

    private static EddnClient Eddn(RecordingHandler handler) =>
        new(new HttpClient(handler), TimeSpan.Zero, TimeProvider.System);

    private static readonly JsonObject Message = new() { ["$schemaRef"] = EddnMessages.CommoditySchema, ["message"] = new JsonObject() };

    [Fact]
    public async Task Eddn_PostsJson_ToTheUploadUrl()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("OK") });

        Assert.Equal(EddnResult.Sent, await Eddn(handler).SendAsync(Message));

        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://eddn.edcd.io:4430/upload/", request.RequestUri!.ToString());
        Assert.Equal("application/json", request.Content!.Headers.ContentType?.MediaType);
        Assert.Equal(Message.ToJsonString(), body);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    [InlineData(HttpStatusCode.UpgradeRequired)]
    public async Task Eddn_RefusedMessages_AreNeverRetried(HttpStatusCode status)
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Status(status));

        Assert.Equal(EddnResult.Rejected, await Eddn(handler).SendAsync(Message));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Eddn_Outage_IsRetried()
    {
        var handler = new RecordingHandler(
            _ => RecordingHandler.Status(HttpStatusCode.ServiceUnavailable),
            _ => throw new HttpRequestException("offline"),
            _ => RecordingHandler.Status(HttpStatusCode.OK));

        Assert.Equal(EddnResult.Sent, await Eddn(handler).SendAsync(Message));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task Eddn_GivesUp_AfterTheLastAttempt()
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Status(HttpStatusCode.ServiceUnavailable));

        Assert.Equal(EddnResult.Failed, await Eddn(handler).SendAsync(Message));
        Assert.Equal(EddnClient.MaxAttempts, handler.Requests.Count);
    }

    [Fact]
    public async Task Eddn_SingleAttempt_LeavesRetriesToTheOutbox()
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Status(HttpStatusCode.ServiceUnavailable));
        var client = new EddnClient(new HttpClient(handler), TimeSpan.FromHours(1), TimeProvider.System, attempts: 1);

        Assert.Equal(EddnResult.Failed, await client.SendAsync(Message));
        Assert.Single(handler.Requests);
    }
}
