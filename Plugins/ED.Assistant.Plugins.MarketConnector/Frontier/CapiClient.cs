using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

namespace ED.Assistant.Plugins.MarketConnector.Frontier;

/// <summary>Frontier splits the galaxy: 4.x clients play Live, 3.8 Horizons clients (and consoles) Legacy.</summary>
public enum Galaxy
{
    Live,
    Legacy
}

public sealed class CapiException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Frontier's Companion API, the "cAPI" EDMC reads the docked station from.</summary>
public interface ICapiClient
{
    /// <summary>GET <paramref name="endpoint"/> ("/profile", "/market", "/shipyard", "/fleetcarrier"); null when signed out.</summary>
    /// <exception cref="CapiException">Frontier can't be reached or refused the request.</exception>
    /// <exception cref="FrontierAuthException">The sign-in can't be refreshed.</exception>
    Task<JsonObject?> GetAsync(Galaxy galaxy, string endpoint, CancellationToken cancellationToken = default);
}

internal sealed class CapiClient : ICapiClient
{
    public const string LiveHost = "https://companion.orerve.net";
    public const string LegacyHost = "https://legacy-companion.orerve.net";

    public const string Profile = "/profile";
    public const string Market = "/market";
    public const string Shipyard = "/shipyard";
    public const string FleetCarrier = "/fleetcarrier";

    private readonly IFrontierSession _session;
    private readonly HttpClient _http;

    public CapiClient(IFrontierSession session) : this(session, MarketHttp.Shared) { }

    internal CapiClient(IFrontierSession session, HttpClient http)
    {
        _session = session;
        _http = http;
    }

    public static string Host(Galaxy galaxy) => galaxy == Galaxy.Legacy ? LegacyHost : LiveHost;

    public async Task<JsonObject?> GetAsync(Galaxy galaxy, string endpoint, CancellationToken cancellationToken = default)
    {
        var url = Host(galaxy) + endpoint;
        for (var attempt = 0; ; attempt++)
        {
            // A 401 means Frontier dropped the token early: refresh once and retry
            var token = await _session.GetAccessTokenAsync(forceRefresh: attempt > 0, cancellationToken);
            if (token is null)
                return null;

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            HttpResponseMessage response;
            try
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                throw new CapiException("Frontier's Companion API can't be reached.", ex);
            }
            catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw new CapiException("Frontier's Companion API didn't answer in time.", ex);
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                    continue;
                if (!response.IsSuccessStatusCode)
                    throw new CapiException($"Frontier's Companion API answered {(int)response.StatusCode} for {endpoint}.");

                await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
                try
                {
                    return await JsonNode.ParseAsync(body, cancellationToken: cancellationToken) as JsonObject
                           ?? throw new CapiException($"Frontier's Companion API sent no data for {endpoint}.");
                }
                catch (System.Text.Json.JsonException ex)
                {
                    throw new CapiException($"Frontier's Companion API sent unreadable data for {endpoint}.", ex);
                }
            }
        }
    }
}
