using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Edsm;

namespace ED.Assistant.Plugins.MarketConnector.Inara;

/// <summary>One upload: the events of one commander.</summary>
internal sealed record InaraUpload(string Commander, string ApiKey, IReadOnlyList<InaraEvent> Events);

/// <summary>Inara's API.</summary>
internal interface IInaraApi
{
    /// <remarks>Outcomes as for EDSM: Sent, Refused (key or app not accepted), Rejected, Failed (retry later).</remarks>
    Task<EdsmReply> SendAsync(InaraUpload upload, CancellationToken cancellationToken = default);
}

/// <summary>
/// POST https://inara.cz/inapi/v1/: a header (app, commander, the commander's API key) and the
/// events, uncompressed JSON. The header's eventStatus decides; per-event errors are only logged.
/// </summary>
internal sealed class InaraClient : IInaraApi
{
    public const string Url = "https://inara.cz/inapi/v1/";
    public const string AppName = "ED Assistant";

    /// <summary>
    /// Inara treats uploads of an app still being developed as tests (no global updates). Set while
    /// the app isn't yet accepted by Inara as a released one.
    /// </summary>
    internal const bool IsBeingDeveloped = true;

    private readonly HttpClient _http;
    private readonly string _appVersion;

    public InaraClient() : this(MarketHttp.Shared, MarketHttp.Version) { }

    internal InaraClient(HttpClient http, string appVersion)
    {
        _http = http;
        _appVersion = appVersion;
    }

    internal JsonObject Body(InaraUpload upload)
    {
        var events = new JsonArray();
        foreach (var e in upload.Events)
        {
            events.Add(new JsonObject
            {
                ["eventName"] = e.Name,
                ["eventTimestamp"] = e.Timestamp.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture),
                ["eventData"] = e.Data.DeepClone()
            });
        }

        return new JsonObject
        {
            ["header"] = new JsonObject
            {
                ["appName"] = AppName,
                ["appVersion"] = _appVersion,
                ["isBeingDeveloped"] = IsBeingDeveloped,
                ["APIkey"] = upload.ApiKey,
                ["commanderName"] = upload.Commander
            },
            ["events"] = events
        };
    }

    public async Task<EdsmReply> SendAsync(InaraUpload upload, CancellationToken cancellationToken = default)
    {
        using var content = new StringContent(Body(upload).ToJsonString());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

        try
        {
            using var response = await _http.PostAsync(Url, content, cancellationToken);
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

    /// <summary>{"header":{"eventStatus":200},"events":[{"eventStatus":200},…]}; an empty reply means "try later".</summary>
    internal static EdsmReply Read(string text)
    {
        JsonObject? reply;
        try
        {
            reply = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            reply = null;
        }

        if (reply?["header"] is not JsonObject header || header["eventStatus"] is not JsonValue status ||
            !status.TryGetValue<int>(out var code))
            return new EdsmReply(EdsmOutcome.Failed, 0, "Inara sent an empty or unreadable reply");

        var message = header["eventStatusText"] is JsonValue t && t.TryGetValue<string>(out var s) ? s : code == 200 ? "OK" : string.Empty;

        if (reply["events"] is JsonArray events)
        {
            foreach (var e in events.OfType<JsonObject>())
            {
                if (e["eventStatus"] is JsonValue n && n.TryGetValue<int>(out var eventCode) && eventCode >= 300)
                    Trace.WriteLine($"Market Connector: Inara event not stored ({eventCode}): {e["eventStatusText"]}");
            }
        }

        return code switch
        {
            >= 200 and < 300 => new EdsmReply(EdsmOutcome.Sent, code, message),
            // The whole batch is cancelled when the key or the app isn't accepted
            400 => new EdsmReply(EdsmOutcome.Refused, code, message),
            >= 500 => new EdsmReply(EdsmOutcome.Failed, code, message),
            _ => new EdsmReply(EdsmOutcome.Rejected, code, message)
        };
    }
}
