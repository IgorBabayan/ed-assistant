using ED.Assistant.Plugins.MarketConnector.Frontier;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>Signing in through the browser, keeping the tokens fresh, and signing out.</summary>
public sealed class FrontierSessionTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-frontier-");
    private readonly ManualTime _time = new(Now);
    private readonly MemoryTokenStore _store = new();
    private readonly FakeAuthApi _api = new();

    public void Dispose() => _folder.Delete(recursive: true);

    private sealed class FakeAuthApi : IFrontierAuthApi
    {
        public List<(string Code, string Verifier, string Redirect)> Exchanges { get; } = [];
        public List<string> Refreshes { get; } = [];
        public Func<FrontierTokens> Refreshed { get; set; } = () => new FrontierTokens("access-2", "refresh-2", Now.AddHours(4));

        public Task<FrontierTokens> ExchangeCodeAsync(string code, string verifier, string redirectUri, CancellationToken cancellationToken)
        {
            Exchanges.Add((code, verifier, redirectUri));
            return Task.FromResult(new FrontierTokens("access-1", "refresh-1", Now.AddHours(4)));
        }

        public Task<FrontierTokens> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
        {
            Refreshes.Add(refreshToken);
            return Task.FromResult(Refreshed());
        }
    }

    /// <summary>A browser that signs in at once: answers the redirect with the code and whatever state it is given.</summary>
    private sealed class FakeBrowser
    {
        private readonly TaskCompletionSource<IReadOnlyDictionary<string, string>> _redirect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? OpenedUrl { get; private set; }
        public Func<string, IReadOnlyDictionary<string, string>> Answer { get; set; } =
            state => new Dictionary<string, string> { ["code"] = "code-1", ["state"] = state };
        public bool Disposed { get; private set; }

        public void Open(string url)
        {
            OpenedUrl = url;
            var state = Uri.UnescapeDataString(url.Split("&state=")[1].Split('&')[0]);
            _redirect.SetResult(Answer(state));
        }

        public IAuthCallback Callback() => new Receiver(this);

        private sealed class Receiver(FakeBrowser browser) : IAuthCallback
        {
            public string RedirectUri => "http://localhost:4242/auth";
            public Task<IReadOnlyDictionary<string, string>> WaitAsync(CancellationToken cancellationToken) => browser._redirect.Task.WaitAsync(cancellationToken);
            public void Dispose() => browser.Disposed = true;
        }
    }

    private FrontierSession Session(FakeBrowser? browser = null)
    {
        browser ??= new FakeBrowser();
        return new FrontierSession(_store, _api, _time, browser.Open, browser.Callback, "client-1");
    }

    [Fact]
    public async Task SignIn_OpensFrontier_ExchangesTheCodeWithItsVerifier_AndKeepsTheTokens()
    {
        var browser = new FakeBrowser();
        var session = Session(browser);
        var changes = 0;
        session.Changed += (_, _) => changes++;

        await session.SignInAsync();

        Assert.True(session.IsSignedIn);
        Assert.Equal(1, changes);
        Assert.True(browser.Disposed);
        Assert.StartsWith("https://auth.frontierstore.net/auth?", browser.OpenedUrl);
        Assert.Contains("client_id=client-1", browser.OpenedUrl);

        var (code, verifier, redirect) = Assert.Single(_api.Exchanges);
        Assert.Equal("code-1", code);
        Assert.Equal("http://localhost:4242/auth", redirect);
        Assert.Contains("code_challenge=" + Uri.EscapeDataString(Pkce.Challenge(verifier)), browser.OpenedUrl);
        Assert.Equal("access-1", _store.Saved?.AccessToken);
    }

    [Fact]
    public async Task SignIn_RejectsAnAnswerToAnotherRequest()
    {
        var browser = new FakeBrowser { Answer = _ => new Dictionary<string, string> { ["code"] = "c", ["state"] = "forged" } };

        await Assert.ThrowsAsync<FrontierAuthException>(() => Session(browser).SignInAsync());

        Assert.Empty(_api.Exchanges);
        Assert.Null(_store.Saved);
    }

    [Fact]
    public async Task SignIn_ShowsFrontiersRefusal()
    {
        var browser = new FakeBrowser
        {
            Answer = _ => new Dictionary<string, string> { ["error"] = "access_denied", ["error_description"] = "User declined" }
        };

        var error = await Assert.ThrowsAsync<FrontierAuthException>(() => Session(browser).SignInAsync());

        Assert.Contains("User declined", error.Message);
        Assert.Empty(_api.Exchanges);
    }

    [Fact]
    public async Task FreshToken_IsUsedAsIs()
    {
        _store.Save(new FrontierTokens("access-1", "refresh-1", Now.AddHours(1), "Jameson"));
        var session = Session();

        Assert.Equal("access-1", await session.GetAccessTokenAsync());
        Assert.Empty(_api.Refreshes);
        Assert.Equal("Jameson", session.Commander);
    }

    [Fact]
    public async Task ExpiringToken_IsRefreshed_Saved_AndKeepsTheCommander()
    {
        _store.Save(new FrontierTokens("access-1", "refresh-1", Now.AddMinutes(1), "Jameson"));
        var session = Session();

        Assert.Equal("access-2", await session.GetAccessTokenAsync());

        Assert.Equal(["refresh-1"], _api.Refreshes);
        Assert.Equal(new FrontierTokens("access-2", "refresh-2", Now.AddHours(4), "Jameson"), _store.Saved);
    }

    [Fact]
    public async Task ForcedRefresh_RefreshesAFreshToken()
    {
        _store.Save(new FrontierTokens("access-1", "refresh-1", Now.AddHours(1)));

        Assert.Equal("access-2", await Session().GetAccessTokenAsync(forceRefresh: true));
    }

    [Fact]
    public async Task ConcurrentCallers_RefreshOnce()
    {
        _store.Save(new FrontierTokens("access-1", "refresh-1", Now));
        var session = Session();

        var tokens = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => session.GetAccessTokenAsync()));

        Assert.All(tokens, t => Assert.Equal("access-2", t));
        Assert.Single(_api.Refreshes);
    }

    [Fact]
    public async Task ExpiredSignIn_SignsOut()
    {
        _store.Save(new FrontierTokens("access-1", "refresh-1", Now));
        _api.Refreshed = () => throw new FrontierAuthException("expired", signInAgain: true);
        var session = Session();

        await Assert.ThrowsAsync<FrontierAuthException>(() => session.GetAccessTokenAsync());

        Assert.False(session.IsSignedIn);
        Assert.Null(_store.Saved);
        Assert.Null(await session.GetAccessTokenAsync());
    }

    [Fact]
    public async Task NetworkTrouble_KeepsTheSignIn()
    {
        _store.Save(new FrontierTokens("access-1", "refresh-1", Now));
        _api.Refreshed = () => throw new FrontierAuthException("offline");
        var session = Session();

        await Assert.ThrowsAsync<FrontierAuthException>(() => session.GetAccessTokenAsync());

        Assert.True(session.IsSignedIn);
        Assert.NotNull(_store.Saved);
    }

    [Fact]
    public void SetCommander_IsSaved_AndSignOutForgetsEverything()
    {
        _store.Save(new FrontierTokens("access-1", "refresh-1", Now.AddHours(1)));
        var session = Session();
        var changes = 0;
        session.Changed += (_, _) => changes++;

        session.SetCommander("Jameson");
        session.SetCommander("Jameson"); // unchanged: no save, no event
        Assert.Equal("Jameson", _store.Saved?.Commander);

        session.SignOut();

        Assert.False(session.IsSignedIn);
        Assert.Null(session.Commander);
        Assert.Equal(1, _store.Deletes);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void TokenFile_RoundTrips_AndIsPrivate()
    {
        var path = Path.Combine(_folder.FullName, "sub", FrontierTokenStore.FileName);
        var store = new FrontierTokenStore(path);
        var tokens = new FrontierTokens("a", "r", Now, "Jameson");

        store.Save(tokens);

        Assert.Equal(tokens, new FrontierTokenStore(path).Load());
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

        store.Delete();
        Assert.Null(store.Load());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"AccessToken":"","RefreshToken":"r","ExpiresAt":"2026-12-04T14:00:00+00:00"}""")]
    public void UnreadableTokenFile_IsSignedOut(string content)
    {
        var path = Path.Combine(_folder.FullName, FrontierTokenStore.FileName);
        File.WriteAllText(path, content);

        Assert.Null(new FrontierTokenStore(path).Load());
    }
}
