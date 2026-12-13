using System.Net;
using ED.Assistant.Plugins.TradeRoute.Routes;

namespace ED.Assistant.Plugins.TradeRoute.Services;

/// <summary>What Spansh answered for a job: its JSON, or that it is still being worked out.</summary>
/// <param name="IsPending">Spansh answered 202: the job is queued or running.</param>
public sealed record SpanshResultsReply(bool IsPending, byte[] Json);

/// <summary>Spansh's results API. Replies are UTF-8 JSON bytes, parsed without a string copy.</summary>
public interface ISpanshResultsClient
{
    /// <summary>The results of <paramref name="job"/>.</summary>
    /// <exception cref="SpanshResultsException">Spansh can't be reached, or has no such job.</exception>
    Task<SpanshResultsReply> GetAsync(string job, CancellationToken cancellationToken = default);
}

public sealed class SpanshResultsException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>GET https://spansh.co.uk/api/results/{job}: 200 with the results, 202 while the job runs.</summary>
internal sealed class SpanshResultsClient : ISpanshResultsClient
{
    private static readonly Lazy<HttpClient> SharedHttp = new(CreateHttpClient);

    private readonly Func<HttpClient> _http;

    public SpanshResultsClient() : this(() => SharedHttp.Value) { }

    internal SpanshResultsClient(Func<HttpClient> http) => _http = http;

    public async Task<SpanshResultsReply> GetAsync(string job, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, SpanshMilkRunFormat.ResultsUrl(job));
        HttpResponseMessage response;
        try
        {
            response = await _http().SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new SpanshResultsException("Spansh can't be reached. Check the connection and try again.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SpanshResultsException("Spansh didn't answer in time. Try again in a moment.", ex);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                throw new SpanshResultsException("Spansh has no milk run for this link any more. Run the search again and copy its link.");
            if (!response.IsSuccessStatusCode)
                throw new SpanshResultsException($"Spansh answered {(int)response.StatusCode} {response.ReasonPhrase}. Try again later.");

            var json = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return new SpanshResultsReply(response.StatusCode == HttpStatusCode.Accepted, json);
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ED-Assistant-Trade-Route-Plugin");
        return client;
    }
}
