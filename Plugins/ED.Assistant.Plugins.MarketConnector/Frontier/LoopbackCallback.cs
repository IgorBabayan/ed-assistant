using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ED.Assistant.Plugins.MarketConnector.Frontier;

/// <summary>
/// Catches Frontier's redirect after the commander signs in: a one-shot HTTP listener on a free
/// loopback port (IPv4 and, where available, IPv6, since browsers may resolve "localhost" to either).
/// A plain socket rather than HttpListener: no URL reservation or admin rights on Windows, same code on
/// every platform. Never reachable from other machines.
/// </summary>
internal sealed class LoopbackCallback : IAuthCallback
{
    public const string CallbackPath = "/auth";
    private const int MaxRequestBytes = 16 * 1024;

    internal const string DonePage =
        "<!doctype html><html><head><meta charset=\"utf-8\"><title>ED Assistant</title></head>" +
        "<body style=\"font-family:sans-serif;text-align:center;margin-top:4em\">" +
        "<h2>ED Assistant is signed in to Frontier</h2><p>You can close this tab.</p></body></html>";

    private readonly List<TcpListener> _listeners = [];

    private LoopbackCallback()
    {
        var v4 = new TcpListener(IPAddress.Loopback, 0);
        v4.Start();
        _listeners.Add(v4);
        Port = ((IPEndPoint)v4.LocalEndpoint).Port;

        if (Socket.OSSupportsIPv6)
        {
            try
            {
                var v6 = new TcpListener(IPAddress.IPv6Loopback, Port);
                v6.Start();
                _listeners.Add(v6);
            }
            catch (SocketException)
            {
                // Port taken on ::1 or IPv6 disabled: browsers fall back to 127.0.0.1
            }
        }
    }

    public int Port { get; }

    /// <summary>"localhost", as EDMC registers it with Frontier.</summary>
    public string RedirectUri => $"http://localhost:{Port}{CallbackPath}";

    public static LoopbackCallback Start() => new();

    /// <summary>
    /// Waits for the browser's request to <see cref="CallbackPath"/> and returns its query parameters.
    /// Other requests (favicon...) get 404 and are skipped.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> WaitAsync(CancellationToken cancellationToken)
    {
        var accepts = _listeners.Select(l => l.AcceptTcpClientAsync(cancellationToken).AsTask()).ToList();
        while (true)
        {
            var done = await Task.WhenAny(accepts);
            var index = accepts.IndexOf(done);
            using var client = await done;
            accepts[index] = _listeners[index].AcceptTcpClientAsync(cancellationToken).AsTask();

            var query = await HandleAsync(client, cancellationToken);
            if (query is not null)
                return query;
        }
    }

    private static async Task<IReadOnlyDictionary<string, string>?> HandleAsync(TcpClient client, CancellationToken cancellationToken)
    {
        var stream = client.GetStream();
        var target = await ReadRequestTargetAsync(stream, cancellationToken);
        var query = target is null ? null : ParseCallback(target);

        var (status, body) = query is null ? ("404 Not Found", "Not found") : ("200 OK", DonePage);
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        try
        {
            await stream.WriteAsync(head, cancellationToken);
            await stream.WriteAsync(bytes, cancellationToken);
        }
        catch (IOException)
        {
            // The browser closed the tab: the code is still good
        }

        return query;
    }

    /// <summary>The request line's target ("/auth?code=..."), or null when it isn't a GET.</summary>
    private static async Task<string?> ReadRequestTargetAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxRequestBytes];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken);
            if (n == 0)
                break;
            read += n;
            if (buffer.AsSpan(0, read).IndexOf("\r\n"u8) >= 0)
                break;
        }

        var text = Encoding.ASCII.GetString(buffer, 0, read);
        var lineEnd = text.IndexOf("\r\n", StringComparison.Ordinal);
        var parts = (lineEnd >= 0 ? text[..lineEnd] : text).Split(' ');
        return parts.Length >= 2 && parts[0] == "GET" ? parts[1] : null;
    }

    /// <summary>The query of a request to <see cref="CallbackPath"/>; null for any other path.</summary>
    internal static IReadOnlyDictionary<string, string>? ParseCallback(string target)
    {
        var questionMark = target.IndexOf('?');
        var path = questionMark >= 0 ? target[..questionMark] : target;
        if (!string.Equals(path, CallbackPath, StringComparison.Ordinal))
            return null;

        var query = new Dictionary<string, string>(StringComparer.Ordinal);
        if (questionMark < 0)
            return query;

        foreach (var pair in target[(questionMark + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            var key = Decode(equals >= 0 ? pair[..equals] : pair);
            query[key] = equals >= 0 ? Decode(pair[(equals + 1)..]) : "";
        }

        return query;
    }

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));

    public void Dispose()
    {
        foreach (var listener in _listeners)
            listener.Stop();
    }
}
