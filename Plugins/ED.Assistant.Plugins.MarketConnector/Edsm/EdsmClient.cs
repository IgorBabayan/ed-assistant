using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ED.Assistant.Plugins.MarketConnector.Edsm;

public enum EdsmOutcome
{
    /// <summary>Stored (or already stored): msgnum 1xx.</summary>
    Sent,

    /// <summary>Commander, API key, software or game version refused (msgnum 2xx): fix the settings first.</summary>
    Refused,

    /// <summary>EDSM couldn't use this upload; sending it again can't help.</summary>
    Rejected,

    /// <summary>EDSM couldn't be reached or failed: worth sending again later.</summary>
    Failed
}

/// <param name="Code">EDSM's msgnum, or the HTTP status when there is none.</param>
public sealed record EdsmReply(EdsmOutcome Outcome, int Code, string Message);

/// <summary>One upload: the events of one game session.</summary>
internal sealed record EdsmUpload(string Commander, string ApiKey, string GameVersion, string GameBuild,
    IReadOnlyList<JsonObject> Events);

/// <summary>EDSM's journal API.</summary>
internal interface IEdsmApi
{
    /// <summary>Events EDSM doesn't store; null when it couldn't be read.</summary>
    Task<IReadOnlySet<string>?> GetDiscardedAsync(CancellationToken cancellationToken = default);

    Task<EdsmReply> SendAsync(EdsmUpload upload, CancellationToken cancellationToken = default);
}

/// <summary>
/// https://www.edsm.net/api-journal-v1: one POST of a JSON body per upload, the events as a list
/// (EDSM works the game state out across them); GET …/discard for the events it doesn't store.
/// </summary>
internal sealed class EdsmClient : IEdsmApi
{
    public const string UploadUrl = "https://www.edsm.net/api-journal-v1";
    public const string DiscardUrl = "https://www.edsm.net/api-journal-v1/discard";
    public const string SoftwareName = "ED Assistant";

    private readonly HttpClient _http;
    private readonly string _softwareVersion;

    public EdsmClient() : this(MarketHttp.Shared, MarketHttp.Version) { }

    internal EdsmClient(HttpClient http, string softwareVersion)
    {
        _http = http;
        _softwareVersion = softwareVersion;
    }

    public async Task<IReadOnlySet<string>?> GetDiscardedAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _http.GetAsync(DiscardUrl, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return null;

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var names = await JsonSerializer.DeserializeAsync<string[]>(stream, cancellationToken: cancellationToken);
            return names is { Length: > 0 } ? new HashSet<string>(names.Where(n => !string.IsNullOrEmpty(n)), StringComparer.Ordinal) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException ||
                                   ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            Trace.WriteLine($"Market Connector: EDSM discard list not read: {ex.Message}");
            return null;
        }
    }

    public async Task<EdsmReply> SendAsync(EdsmUpload upload, CancellationToken cancellationToken = default)
    {
        var events = new JsonArray();
        foreach (var e in upload.Events)
            events.Add(e.DeepClone());

        var body = new JsonObject
        {
            ["commanderName"] = upload.Commander,
            ["apiKey"] = upload.ApiKey,
            ["fromSoftware"] = SoftwareName,
            ["fromSoftwareVersion"] = _softwareVersion,
            ["fromGameVersion"] = upload.GameVersion,
            ["fromGameBuild"] = upload.GameBuild,
            ["message"] = events
        };

        using var content = new StringContent(body.ToJsonString());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

        try
        {
            using var response = await _http.PostAsync(UploadUrl, content, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);

            if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
                return new EdsmReply(EdsmOutcome.Failed, (int)response.StatusCode, response.ReasonPhrase ?? "Server error");
            if (!response.IsSuccessStatusCode)
                return new EdsmReply(EdsmOutcome.Rejected, (int)response.StatusCode, response.ReasonPhrase ?? "Request refused");

            return Read(text);
        }
        catch (HttpRequestException ex)
        {
            return new EdsmReply(EdsmOutcome.Failed, 0, ex.Message);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return new EdsmReply(EdsmOutcome.Failed, 0, ex.Message);
        }
    }

    /// <summary>{"msgnum":100,"msg":"OK","events":[…]}: the batch's code decides; event codes are only logged.</summary>
    internal static EdsmReply Read(string text)
    {
        JsonObject? reply;
        try
        {
            reply = JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            reply = null;
        }

        if (reply?["msgnum"] is not JsonValue number || !number.TryGetValue<int>(out var code))
            return new EdsmReply(EdsmOutcome.Failed, 0, "EDSM sent an unreadable reply");

        var message = reply["msg"] is JsonValue m && m.TryGetValue<string>(out var s) ? s : string.Empty;

        if (reply["events"] is JsonArray events)
        {
            foreach (var e in events.OfType<JsonObject>())
            {
                if (e["msgnum"] is JsonValue n && n.TryGetValue<int>(out var eventCode) && eventCode / 100 != 1)
                    Trace.WriteLine($"Market Connector: EDSM event not stored ({eventCode}): {e["msg"]}");
            }
        }

        return (code / 100) switch
        {
            1 => new EdsmReply(EdsmOutcome.Sent, code, message),
            2 => new EdsmReply(EdsmOutcome.Refused, code, message),
            5 => new EdsmReply(EdsmOutcome.Failed, code, message),
            _ => new EdsmReply(EdsmOutcome.Rejected, code, message)
        };
    }
}
