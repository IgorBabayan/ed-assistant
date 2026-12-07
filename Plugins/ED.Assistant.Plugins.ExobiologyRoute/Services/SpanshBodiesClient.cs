using System.Net;
using System.Text;
using ED.Assistant.Plugins.ExobiologyRoute.Routes;

namespace ED.Assistant.Plugins.ExobiologyRoute.Services;

/// <summary>Spansh's body search API. Replies are UTF-8 JSON bytes, parsed without a string copy.</summary>
public interface ISpanshBodiesClient
{
    /// <summary>The saved search behind a body search link, with its first results.</summary>
    /// <exception cref="SpanshBodiesException">Spansh can't be reached, or has no such search.</exception>
    Task<byte[]> RecallAsync(string reference, CancellationToken cancellationToken = default);

    /// <summary>One page of results for <paramref name="request"/> (the saved search with its page and size).</summary>
    /// <exception cref="SpanshBodiesException">Spansh can't be reached, or refused the search.</exception>
    Task<byte[]> SearchAsync(string request, CancellationToken cancellationToken = default);
}

public sealed class SpanshBodiesException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// GET https://spansh.co.uk/api/bodies/search/recall/{reference} gives the saved search; POST
/// https://spansh.co.uk/api/bodies/search with it (and "page"/"size") gives its pages.
/// </summary>
internal sealed class SpanshBodiesClient : ISpanshBodiesClient
{
    private static readonly Lazy<HttpClient> SharedHttp = new(CreateHttpClient);

    private readonly Func<HttpClient> _http;

    public SpanshBodiesClient() : this(() => SharedHttp.Value) { }

    internal SpanshBodiesClient(Func<HttpClient> http) => _http = http;

    public Task<byte[]> RecallAsync(string reference, CancellationToken cancellationToken = default) =>
        SendAsync(() => new HttpRequestMessage(HttpMethod.Get, SpanshBodiesFormat.RecallApi + Uri.EscapeDataString(reference)), cancellationToken);

    public Task<byte[]> SearchAsync(string request, CancellationToken cancellationToken = default) =>
        SendAsync(() => new HttpRequestMessage(HttpMethod.Post, SpanshBodiesFormat.SearchApi)
        {
            Content = new StringContent(request, Encoding.UTF8, "application/json")
        }, cancellationToken);

    private async Task<byte[]> SendAsync(Func<HttpRequestMessage> create, CancellationToken cancellationToken)
    {
        using var request = create();
        HttpResponseMessage response;
        try
        {
            response = await _http().SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new SpanshBodiesException("Spansh can't be reached. Check the connection, or import the search's CSV instead.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SpanshBodiesException("Spansh didn't answer in time. Try again in a moment.", ex);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                throw new SpanshBodiesException("Spansh has no body search for this link. Run the search again and copy its link.");
            if (response.StatusCode == HttpStatusCode.BadRequest)
                throw new SpanshBodiesException("Spansh refused the search. Open it on spansh.co.uk and save it again.");
            if (!response.IsSuccessStatusCode)
                throw new SpanshBodiesException($"Spansh answered {(int)response.StatusCode} {response.ReasonPhrase}. Try again later.");

            return await response.Content.ReadAsByteArrayAsync(cancellationToken);
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(60)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ED-Assistant-Exobiology-Route-Plugin");
        return client;
    }
}
