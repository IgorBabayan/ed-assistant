using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace ED.Assistant.Plugins.MarketConnector.Eddn;

public enum EddnResult
{
    Sent,

    /// <summary>EDDN refused the message itself (schema, size): sending it again can't help.</summary>
    Rejected,

    /// <summary>EDDN couldn't be reached or was down, through every retry.</summary>
    Failed
}

/// <summary>Uploads one message to the Elite Dangerous Data Network.</summary>
public interface IEddnSender
{
    Task<EddnResult> SendAsync(JsonObject message, CancellationToken cancellationToken = default);
}

/// <summary>
/// POST https://eddn.edcd.io:4430/upload/ as JSON. Follows EDDN's rules: 400/413/426 are never retried,
/// other failures are retried no sooner than a minute later. The outbox's client tries once: its
/// queue retries later, and keeps the message across restarts.
/// </summary>
internal sealed class EddnClient : IEddnSender
{
    public const string UploadUrl = "https://eddn.edcd.io:4430/upload/";
    internal const int MaxAttempts = 3;

    private readonly HttpClient _http;
    private readonly TimeSpan _retryDelay;
    private readonly TimeProvider _time;
    private readonly int _attempts;

    public EddnClient() : this(MarketHttp.Shared, TimeSpan.FromMinutes(1), TimeProvider.System) { }

    internal EddnClient(HttpClient http, TimeSpan retryDelay, TimeProvider time, int attempts = MaxAttempts)
    {
        _http = http;
        _retryDelay = retryDelay;
        _time = time;
        _attempts = Math.Max(1, attempts);
    }

    public async Task<EddnResult> SendAsync(JsonObject message, CancellationToken cancellationToken = default)
    {
        // Serialized once: retries resend the same bytes
        var body = message.ToJsonString();
        var schema = (string?)message["$schemaRef"];

        for (var attempt = 1; ; attempt++)
        {
            using var content = new StringContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

            HttpStatusCode? status = null;
            string? reason;
            try
            {
                using var response = await _http.PostAsync(UploadUrl, content, cancellationToken);
                if (response.IsSuccessStatusCode)
                    return EddnResult.Sent;

                status = response.StatusCode;
                reason = await response.Content.ReadAsStringAsync(cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                reason = ex.Message;
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                reason = ex.Message;
            }

            if (status is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge or HttpStatusCode.UpgradeRequired)
            {
                Trace.WriteLine($"Market Connector: EDDN rejected {schema} ({(int)status}): {reason}");
                return EddnResult.Rejected;
            }

            if (attempt >= _attempts)
            {
                Trace.WriteLine($"Market Connector: EDDN upload of {schema} failed: {reason}");
                return EddnResult.Failed;
            }

            await Task.Delay(_retryDelay, _time, cancellationToken);
        }
    }
}
