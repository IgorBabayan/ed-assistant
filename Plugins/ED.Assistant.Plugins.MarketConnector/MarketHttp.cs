namespace ED.Assistant.Plugins.MarketConnector;

/// <summary>One HttpClient for Frontier's sign-in, CAPI and EDDN: one connection pool, created on first use.</summary>
internal static class MarketHttp
{
    private static readonly Lazy<HttpClient> Client = new(Create);

    public static HttpClient Shared => Client.Value;

    /// <summary>The plugin's version, sent to EDDN as softwareVersion and to Frontier in the User-Agent.</summary>
    public static string Version { get; } = typeof(MarketHttp).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    private static HttpClient Create()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"ED-Assistant-MarketConnector/{Version}");
        return client;
    }
}
