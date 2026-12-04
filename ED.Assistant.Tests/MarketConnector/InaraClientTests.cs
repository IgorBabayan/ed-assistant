using System.Net;
using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Edsm;
using ED.Assistant.Plugins.MarketConnector.Inara;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>Inara's API: one JSON POST with the app and commander header, the header's status decides.</summary>
public sealed class InaraClientTests
{
    private static InaraUpload Upload() => new("Jameson", "key",
    [
        new InaraEvent("addCommanderTravelFSDJump", new DateTimeOffset(2026, 12, 4, 14, 0, 0, TimeSpan.Zero),
            new JsonObject { ["starsystemName"] = "Sol" }, "Jameson")
    ]);

    [Fact]
    public async Task Upload_PostsHeaderAndEvents()
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Json("""{"header":{"eventStatus":200},"events":[{"eventStatus":200}]}"""));
        var client = new InaraClient(new HttpClient(handler), "0.4.0");

        var reply = await client.SendAsync(Upload());

        Assert.Equal(EdsmOutcome.Sent, reply.Outcome);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(InaraClient.Url, request.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Post, request.Method);
        var json = JsonNode.Parse(body!)!;
        Assert.Equal("ED Assistant", (string?)json["header"]!["appName"]);
        Assert.Equal("0.4.0", (string?)json["header"]!["appVersion"]);
        Assert.Equal("key", (string?)json["header"]!["APIkey"]);
        Assert.Equal("Jameson", (string?)json["header"]!["commanderName"]);
        Assert.NotNull(json["header"]!["isBeingDeveloped"]);
        var e = json["events"]![0]!;
        Assert.Equal("addCommanderTravelFSDJump", (string?)e["eventName"]);
        Assert.Equal("2026-12-04T14:00:00Z", (string?)e["eventTimestamp"]);
        Assert.Equal("Sol", (string?)e["eventData"]!["starsystemName"]);
    }

    [Theory]
    [InlineData("""{"header":{"eventStatus":200}}""", EdsmOutcome.Sent, 200)]
    [InlineData("""{"header":{"eventStatus":202,"eventStatusText":"Multiple matches"}}""", EdsmOutcome.Sent, 202)]
    [InlineData("""{"header":{"eventStatus":204}}""", EdsmOutcome.Sent, 204)]
    [InlineData("""{"header":{"eventStatus":400,"eventStatusText":"Invalid API key"}}""", EdsmOutcome.Refused, 400)]
    [InlineData("""{"header":{"eventStatus":500}}""", EdsmOutcome.Failed, 500)]
    [InlineData("", EdsmOutcome.Failed, 0)]
    [InlineData("<html/>", EdsmOutcome.Failed, 0)]
    public void Reply_HeaderStatusDecides(string text, EdsmOutcome outcome, int code)
    {
        var reply = InaraClient.Read(text);

        Assert.Equal(outcome, reply.Outcome);
        Assert.Equal(code, reply.Code);
    }

    [Fact]
    public void Reply_KeepsInarasMessage() =>
        Assert.Equal("Invalid API key", InaraClient.Read("""{"header":{"eventStatus":400,"eventStatusText":"Invalid API key"}}""").Message);

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, EdsmOutcome.Failed)]
    [InlineData(HttpStatusCode.Forbidden, EdsmOutcome.Rejected)]
    public async Task HttpErrors(HttpStatusCode status, EdsmOutcome outcome)
    {
        var client = new InaraClient(new HttpClient(new RecordingHandler(_ => RecordingHandler.Status(status))), "0.4.0");

        Assert.Equal(outcome, (await client.SendAsync(Upload())).Outcome);
    }

    [Fact]
    public async Task Unreachable_IsFailed()
    {
        var client = new InaraClient(new HttpClient(new RecordingHandler(_ => throw new HttpRequestException("offline"))), "0.4.0");

        Assert.Equal(EdsmOutcome.Failed, (await client.SendAsync(Upload())).Outcome);
    }
}
