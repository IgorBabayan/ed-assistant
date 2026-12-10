using System.Net;
using ED.Assistant.Plugins.GalaxyPlotter.Routes;

namespace ED.Assistant.Plugins.GalaxyPlotter.Services;

/// <summary>Fetches a plotted route from Spansh's results API. Replies are UTF-8 JSON bytes, parsed without a string copy.</summary>
public interface IGalaxyPlotterClient
{
    /// <summary>The results JSON of <paramref name="job"/>; waits while Spansh is still plotting it.</summary>
    /// <exception cref="GalaxyPlotterException">Spansh can't be reached, or has no such route.</exception>
    Task<byte[]> GetResultsAsync(string job, CancellationToken cancellationToken = default);
}

public sealed class GalaxyPlotterException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// GET https://spansh.co.uk/api/results/{job}: 202 while the route is being plotted, then 200 with
/// the result. A results page opened in the browser is already plotted, so it answers at once.
/// </summary>
internal sealed class GalaxyPlotterClient : IGalaxyPlotterClient
{
    private const int MaxWaits = 30;
    private static readonly Lazy<HttpClient> SharedHttp = new(CreateHttpClient);

    private readonly Func<HttpClient> _http;
    private readonly TimeSpan _wait;

    public GalaxyPlotterClient() : this(() => SharedHttp.Value, TimeSpan.FromSeconds(1)) { }

    internal GalaxyPlotterClient(Func<HttpClient> http, TimeSpan wait)
    {
        _http = http;
        _wait = wait;
    }

    public async Task<byte[]> GetResultsAsync(string job, CancellationToken cancellationToken = default)
    {
        var url = GalaxyPlotterFormat.ResultsApi + Uri.EscapeDataString(job);
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                response = await _http().GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                throw new GalaxyPlotterException("Spansh can't be reached. Check the connection and try again.", ex);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new GalaxyPlotterException("Spansh didn't answer in time. Try again in a moment.", ex);
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.Accepted)
                {
                    if (attempt >= MaxWaits)
                        throw new GalaxyPlotterException("Spansh is still plotting this route. Try again in a moment.");
                    await Task.Delay(_wait, cancellationToken);
                    continue;
                }

                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.BadRequest)
                    throw new GalaxyPlotterException("Spansh has no route for this link (results expire after a while). Plot it again.");
                if (!response.IsSuccessStatusCode)
                    throw new GalaxyPlotterException($"Spansh answered {(int)response.StatusCode} {response.ReasonPhrase}. Try again later.");

                return await response.Content.ReadAsByteArrayAsync(cancellationToken);
            }
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ED-Assistant-Galaxy-Plotter-Plugin");
        return client;
    }
}
