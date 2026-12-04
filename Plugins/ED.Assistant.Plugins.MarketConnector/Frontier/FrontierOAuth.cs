using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ED.Assistant.Plugins.MarketConnector.Frontier;

/// <summary>Frontier's OAuth2 service (auth.frontierstore.net), used the way EDMC uses it: PKCE, no client secret.</summary>
internal static class FrontierOAuth
{
    /// <summary>ED Assistant's client, registered at user.frontierstore.net/developer. Not a secret: PKCE needs none.</summary>
    public const string ClientId = "e0b1c797-f463-4b0b-94d8-ee6b8dfe880c";

    public const string AuthHost = "https://auth.frontierstore.net";
    public const string AuthorizeUrl = AuthHost + "/auth";
    public const string TokenUrl = AuthHost + "/token";

    /// <summary>"capi" alone gets tokens CAPI then rejects as incomplete; "auth capi" is what works.</summary>
    public const string Scope = "auth capi";

    /// <summary>Frontier, Steam, Epic, Xbox and PlayStation sign-ins.</summary>
    public const string Audience = "all";

    /// <summary>The browser page the commander signs in on.</summary>
    public static string BuildAuthorizeUrl(string clientId, string redirectUri, string codeChallenge, string state) =>
        AuthorizeUrl +
        "?response_type=code" +
        "&audience=" + Uri.EscapeDataString(Audience) +
        "&scope=" + Uri.EscapeDataString(Scope) +
        "&client_id=" + Uri.EscapeDataString(clientId) +
        "&code_challenge=" + Uri.EscapeDataString(codeChallenge) +
        "&code_challenge_method=S256" +
        "&state=" + Uri.EscapeDataString(state) +
        "&redirect_uri=" + Uri.EscapeDataString(redirectUri);
}

/// <summary>RFC 7636 proof key: a random verifier kept here, its SHA-256 sent to the browser.</summary>
internal static class Pkce
{
    public static string CreateVerifier() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string CreateState() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    public static string Challenge(string verifier) =>
        Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
}

/// <summary>Access and refresh token of one Frontier account.</summary>
/// <param name="Commander">The CAPI commander of this account, once known; data is only sent while it plays.</param>
public sealed record FrontierTokens(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, string? Commander = null);

/// <param name="SignInAgain">The saved sign-in is no longer accepted: the commander has to sign in again.</param>
public sealed class FrontierAuthException(string message, bool signInAgain = false, Exception? inner = null)
    : Exception(message, inner)
{
    public bool SignInAgain { get; } = signInAgain;
}

/// <summary>The token endpoint.</summary>
internal interface IFrontierAuthApi
{
    Task<FrontierTokens> ExchangeCodeAsync(string code, string verifier, string redirectUri, CancellationToken cancellationToken);

    /// <summary>Frontier replaces the refresh token too: save the result.</summary>
    Task<FrontierTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken);
}

internal sealed class FrontierAuthApi : IFrontierAuthApi
{
    private readonly HttpClient _http;
    private readonly string _clientId;
    private readonly TimeProvider _time;

    public FrontierAuthApi() : this(MarketHttp.Shared, FrontierOAuth.ClientId, TimeProvider.System) { }

    internal FrontierAuthApi(HttpClient http, string clientId, TimeProvider time)
    {
        _http = http;
        _clientId = clientId;
        _time = time;
    }

    public Task<FrontierTokens> ExchangeCodeAsync(string code, string verifier, string redirectUri, CancellationToken cancellationToken) =>
        PostAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["client_id"] = _clientId,
            ["code_verifier"] = verifier,
            ["code"] = code,
            ["redirect_uri"] = redirectUri
        }, refreshing: false, cancellationToken);

    public Task<FrontierTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken) =>
        PostAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = _clientId,
            ["refresh_token"] = refreshToken
        }, refreshing: true, cancellationToken);

    private async Task<FrontierTokens> PostAsync(Dictionary<string, string> form, bool refreshing, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsync(FrontierOAuth.TokenUrl, new FormUrlEncodedContent(form), cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new FrontierAuthException("Frontier's sign-in service can't be reached.", inner: ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new FrontierAuthException("Frontier's sign-in service didn't answer in time.", inner: ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);

            // 400/401 on a refresh: the refresh token expired or a newer sign-in replaced it
            if (!response.IsSuccessStatusCode)
                throw new FrontierAuthException(
                    $"Frontier refused the sign-in ({(int)response.StatusCode}).",
                    signInAgain: refreshing && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);

            return Parse(body, _time.GetUtcNow());
        }
    }

    internal static FrontierTokens Parse(string body, DateTimeOffset now)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            var access = root.GetProperty("access_token").GetString();
            var refresh = root.GetProperty("refresh_token").GetString();
            var expiresIn = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var seconds) ? seconds : 3600;
            if (string.IsNullOrEmpty(access) || string.IsNullOrEmpty(refresh))
                throw new FrontierAuthException("Frontier's sign-in answer had no token.");
            return new FrontierTokens(access, refresh, now.AddSeconds(expiresIn));
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new FrontierAuthException("Frontier's sign-in answer couldn't be read.", inner: ex);
        }
    }
}
