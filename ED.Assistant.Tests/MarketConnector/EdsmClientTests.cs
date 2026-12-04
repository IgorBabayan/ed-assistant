using System.Net;
using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Edsm;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>EDSM's journal API: one JSON POST per upload, msgnum decides what happened.</summary>
public sealed class EdsmClientTests
{
    private static EdsmUpload Upload(params string[] events) =>
        new("Jameson", "key", "4.2.0.100", "r1 ", [.. events.Select(e => JsonNode.Parse(e)!.AsObject())]);

    private static (EdsmClient Client, RecordingHandler Handler) Client(params Func<HttpRequestMessage, HttpResponseMessage>[] replies)
    {
        var handler = new RecordingHandler(replies);
        return (new EdsmClient(new HttpClient(handler), "0.3.0"), handler);
    }

    [Fact]
    public async Task Upload_PostsTheSessionAndEvents_AsJson()
    {
        var (client, handler) = Client(_ => RecordingHandler.Json("""{"msgnum":100,"msg":"OK","events":[{"msgnum":100,"msg":"OK"}]}"""));

        var reply = await client.SendAsync(Upload("""{"timestamp":"2026-12-04T14:00:00Z","event":"FSDJump","_systemName":"Sol"}"""));

        Assert.Equal(EdsmOutcome.Sent, reply.Outcome);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(EdsmClient.UploadUrl, request.RequestUri!.ToString());
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);

        var json = JsonNode.Parse(body!)!;
        Assert.Equal("Jameson", (string?)json["commanderName"]);
        Assert.Equal("key", (string?)json["apiKey"]);
        Assert.Equal("ED Assistant", (string?)json["fromSoftware"]);
        Assert.Equal("0.3.0", (string?)json["fromSoftwareVersion"]);
        Assert.Equal("4.2.0.100", (string?)json["fromGameVersion"]);
        Assert.Equal("r1 ", (string?)json["fromGameBuild"]);
        Assert.Equal("Sol", (string?)json["message"]![0]!["_systemName"]);
    }

    [Theory]
    [InlineData("""{"msgnum":100,"msg":"OK"}""", EdsmOutcome.Sent, 100)]
    [InlineData("""{"msgnum":101,"msg":"Message already stored"}""", EdsmOutcome.Sent, 101)]
    [InlineData("""{"msgnum":203,"msg":"Commander name/API Key not found"}""", EdsmOutcome.Refused, 203)]
    [InlineData("""{"msgnum":208,"msg":"Game version too old"}""", EdsmOutcome.Refused, 208)]
    [InlineData("""{"msgnum":302,"msg":"Message could not be decoded"}""", EdsmOutcome.Rejected, 302)]
    [InlineData("""{"msgnum":500,"msg":"Exception"}""", EdsmOutcome.Failed, 500)]
    [InlineData("""<html>busy</html>""", EdsmOutcome.Failed, 0)]
    [InlineData("""{"msg":"no code"}""", EdsmOutcome.Failed, 0)]
    public void Reply_MsgnumDecides(string text, EdsmOutcome outcome, int code)
    {
        var reply = EdsmClient.Read(text);

        Assert.Equal(outcome, reply.Outcome);
        Assert.Equal(code, reply.Code);
    }

    [Fact]
    public void Reply_KeepsEdsmsMessage() =>
        Assert.Equal("Commander name/API Key not found", EdsmClient.Read("""{"msgnum":203,"msg":"Commander name/API Key not found"}""").Message);

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, EdsmOutcome.Failed)]
    [InlineData(HttpStatusCode.TooManyRequests, EdsmOutcome.Failed)]
    [InlineData(HttpStatusCode.Forbidden, EdsmOutcome.Rejected)]
    public async Task HttpErrors(HttpStatusCode status, EdsmOutcome outcome)
    {
        var (client, _) = Client(_ => RecordingHandler.Status(status));

        var reply = await client.SendAsync(Upload("""{"timestamp":"2026-12-04T14:00:00Z","event":"FSDJump"}"""));

        Assert.Equal(outcome, reply.Outcome);
        Assert.Equal((int)status, reply.Code);
    }

    [Fact]
    public async Task Unreachable_IsFailed()
    {
        var (client, _) = Client(_ => throw new HttpRequestException("No route to host"));

        var reply = await client.SendAsync(Upload("""{"timestamp":"2026-12-04T14:00:00Z","event":"FSDJump"}"""));

        Assert.Equal(EdsmOutcome.Failed, reply.Outcome);
        Assert.Equal("No route to host", reply.Message);
    }

    [Fact]
    public async Task DiscardList_IsRead()
    {
        var (client, handler) = Client(_ => RecordingHandler.Json("""["Music","ReceiveText",""]"""));

        var discarded = await client.GetDiscardedAsync();

        Assert.Equal(new[] { "Music", "ReceiveText" }, discarded!.Order());
        Assert.Equal(EdsmClient.DiscardUrl, handler.Requests.Single().Request.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Get, handler.Requests.Single().Request.Method);
    }

    [Theory]
    [InlineData("""{"not":"a list"}""")]
    [InlineData("""[]""")]
    public async Task DiscardList_Unreadable_IsNull(string json)
    {
        var (client, _) = Client(_ => RecordingHandler.Json(json));
        Assert.Null(await client.GetDiscardedAsync());

        var (down, _) = Client(_ => RecordingHandler.Status(HttpStatusCode.BadGateway));
        Assert.Null(await down.GetDiscardedAsync());

        var (offline, _) = Client(_ => throw new HttpRequestException("offline"));
        Assert.Null(await offline.GetDiscardedAsync());
    }
}
