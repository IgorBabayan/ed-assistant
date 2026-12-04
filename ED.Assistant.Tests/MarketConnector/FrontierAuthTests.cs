using System.Net;
using System.Net.Sockets;
using ED.Assistant.Plugins.MarketConnector.Frontier;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>Frontier's OAuth2 PKCE sign-in: the browser URL, the token endpoint and the local redirect catcher.</summary>
public sealed class FrontierAuthTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Pkce_Challenge_IsTheRfc7636Example()
    {
        // RFC 7636 appendix B
        Assert.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", Pkce.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"));
    }

    [Fact]
    public void Pkce_Verifiers_AreRandomAndUrlSafe()
    {
        var a = Pkce.CreateVerifier();
        var b = Pkce.CreateVerifier();

        Assert.NotEqual(a, b);
        Assert.Equal(43, a.Length); // 32 bytes, base64url without padding
        Assert.DoesNotContain('=', a);
        Assert.DoesNotContain('+', a);
        Assert.DoesNotContain('/', a);
    }

    [Fact]
    public void AuthorizeUrl_AsksForAuthAndCapi_WithS256AndTheRedirect()
    {
        var url = FrontierOAuth.BuildAuthorizeUrl("client-1", "http://localhost:5000/auth", "challenge", "state-1");

        Assert.StartsWith("https://auth.frontierstore.net/auth?response_type=code", url);
        Assert.Contains("&scope=auth%20capi", url);
        Assert.Contains("&audience=all", url);
        Assert.Contains("&client_id=client-1", url);
        Assert.Contains("&code_challenge=challenge&code_challenge_method=S256", url);
        Assert.Contains("&state=state-1", url);
        Assert.Contains("&redirect_uri=http%3A%2F%2Flocalhost%3A5000%2Fauth", url);
    }

    [Fact]
    public void ClientId_IsEdAssistantsRegisteredClient()
    {
        Assert.Equal("e0b1c797-f463-4b0b-94d8-ee6b8dfe880c", FrontierOAuth.ClientId);
    }

    [Fact]
    public async Task ExchangeCode_PostsTheVerifier_AndReadsTheTokens()
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Json(
            """{"access_token":"access-1","token_type":"Bearer","expires_in":14400,"refresh_token":"refresh-1"}"""));
        var api = new FrontierAuthApi(new HttpClient(handler), "client-1", new ManualTime(Now));

        var tokens = await api.ExchangeCodeAsync("code-1", "verifier-1", "http://localhost:5000/auth", CancellationToken.None);

        Assert.Equal(new FrontierTokens("access-1", "refresh-1", Now.AddHours(4)), tokens);
        var (request, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://auth.frontierstore.net/token", request.RequestUri!.ToString());
        Assert.Equal("grant_type=authorization_code&client_id=client-1&code_verifier=verifier-1&code=code-1" +
                     "&redirect_uri=http%3A%2F%2Flocalhost%3A5000%2Fauth", body);
    }

    [Fact]
    public async Task Refresh_PostsTheRefreshToken()
    {
        var handler = new RecordingHandler(_ => RecordingHandler.Json(
            """{"access_token":"access-2","expires_in":60,"refresh_token":"refresh-2"}"""));
        var api = new FrontierAuthApi(new HttpClient(handler), "client-1", new ManualTime(Now));

        var tokens = await api.RefreshAsync("refresh-1", CancellationToken.None);

        Assert.Equal(new FrontierTokens("access-2", "refresh-2", Now.AddMinutes(1)), tokens);
        Assert.Equal("grant_type=refresh_token&client_id=client-1&refresh_token=refresh-1", handler.Requests[0].Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task RefusedRefresh_AsksToSignInAgain(HttpStatusCode status)
    {
        var api = new FrontierAuthApi(new HttpClient(new RecordingHandler(_ => RecordingHandler.Status(status))), "c", new ManualTime(Now));

        var error = await Assert.ThrowsAsync<FrontierAuthException>(() => api.RefreshAsync("old", CancellationToken.None));

        Assert.True(error.SignInAgain);
    }

    [Fact]
    public async Task ServerError_IsNotASignOut()
    {
        var api = new FrontierAuthApi(new HttpClient(new RecordingHandler(_ => RecordingHandler.Status(HttpStatusCode.BadGateway))), "c", new ManualTime(Now));

        var error = await Assert.ThrowsAsync<FrontierAuthException>(() => api.RefreshAsync("old", CancellationToken.None));

        Assert.False(error.SignInAgain);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"token_type":"Bearer"}""")]
    [InlineData("""{"access_token":"","refresh_token":"r"}""")]
    public void UnreadableTokenAnswer_IsAnAuthError(string body)
    {
        Assert.Throws<FrontierAuthException>(() => FrontierAuthApi.Parse(body, Now));
    }

    [Fact]
    public void Callback_ReadsTheQueryOfAuthOnly()
    {
        var query = LoopbackCallback.ParseCallback("/auth?code=a%2Fb&state=x+y&empty");

        Assert.NotNull(query);
        Assert.Equal("a/b", query["code"]);
        Assert.Equal("x y", query["state"]);
        Assert.Equal("", query["empty"]);
        Assert.Null(LoopbackCallback.ParseCallback("/favicon.ico"));
        Assert.Empty(LoopbackCallback.ParseCallback("/auth")!);
    }

    [Fact]
    public async Task Callback_AnswersTheBrowser_AndSkipsOtherRequests()
    {
        using var callback = LoopbackCallback.Start();
        Assert.Equal($"http://localhost:{callback.Port}/auth", callback.RedirectUri);

        var wait = callback.WaitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(10)).Token);
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });

        using var favicon = await http.GetAsync($"http://127.0.0.1:{callback.Port}/favicon.ico");
        Assert.Equal(HttpStatusCode.NotFound, favicon.StatusCode);
        Assert.False(wait.IsCompleted);

        using var redirect = await http.GetAsync($"http://127.0.0.1:{callback.Port}/auth?code=c1&state=s1");
        Assert.Equal(HttpStatusCode.OK, redirect.StatusCode);
        Assert.Contains("You can close this tab", await redirect.Content.ReadAsStringAsync());

        var query = await wait;
        Assert.Equal("c1", query["code"]);
        Assert.Equal("s1", query["state"]);
    }

    [Fact]
    public async Task Callback_ListensOnLoopbackOnly_AndStopsOnDispose()
    {
        int port;
        using (var callback = LoopbackCallback.Start())
            port = callback.Port;

        using var client = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(IPAddress.Loopback, port));
    }
}
