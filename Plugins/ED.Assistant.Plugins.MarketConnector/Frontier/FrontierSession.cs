using System.Diagnostics;

namespace ED.Assistant.Plugins.MarketConnector.Frontier;

/// <summary>The commander's Frontier account, as EDMC's "Frontier" sign-in: sign in once in the browser, then tokens refresh on their own.</summary>
public interface IFrontierSession
{
    bool IsSignedIn { get; }

    /// <summary>The CAPI commander of the signed-in account, once read.</summary>
    string? Commander { get; }

    /// <summary>Raised (on any thread) when the account signs in or out, or its commander becomes known.</summary>
    event EventHandler? Changed;

    /// <summary>Opens Frontier's sign-in page in the browser and waits (up to 5 minutes) for the commander to finish.</summary>
    /// <exception cref="FrontierAuthException">Sign-in was refused, timed out, or Frontier can't be reached.</exception>
    Task SignInAsync(CancellationToken cancellationToken = default);

    void SignOut();

    /// <summary>
    /// A valid access token, refreshed first when it is about to expire (or when <paramref name="forceRefresh"/>,
    /// after CAPI refused it); null when signed out.
    /// </summary>
    /// <exception cref="FrontierAuthException">Refreshing failed; when <see cref="FrontierAuthException.SignInAgain"/> the session signed out.</exception>
    Task<string?> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);

    void SetCommander(string commander);
}

/// <summary>Receives the browser's redirect (<see cref="LoopbackCallback"/>; a fake in tests).</summary>
internal interface IAuthCallback : IDisposable
{
    string RedirectUri { get; }
    Task<IReadOnlyDictionary<string, string>> WaitAsync(CancellationToken cancellationToken);
}

internal sealed class FrontierSession : IFrontierSession
{
    internal static readonly TimeSpan SignInTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Refresh a bit before expiry so a request never goes out with a token that dies on the way.</summary>
    internal static readonly TimeSpan RefreshMargin = TimeSpan.FromMinutes(2);

    private readonly IFrontierTokenStore _store;
    private readonly IFrontierAuthApi _api;
    private readonly TimeProvider _time;
    private readonly Action<string> _openBrowser;
    private readonly Func<IAuthCallback> _callback;
    private readonly string _clientId;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile FrontierTokens? _tokens;

    public FrontierSession(IFrontierTokenStore store, IFrontierAuthApi api)
        : this(store, api, TimeProvider.System, ShellLauncher.Open, LoopbackCallback.Start, FrontierOAuth.ClientId)
    {
    }

    internal FrontierSession(IFrontierTokenStore store, IFrontierAuthApi api, TimeProvider time,
        Action<string> openBrowser, Func<IAuthCallback> callback, string clientId)
    {
        _store = store;
        _api = api;
        _time = time;
        _openBrowser = openBrowser;
        _callback = callback;
        _clientId = clientId;
        _tokens = store.Load();
    }

    public bool IsSignedIn => _tokens is not null;

    public string? Commander => _tokens?.Commander;

    public event EventHandler? Changed;

    public async Task SignInAsync(CancellationToken cancellationToken = default)
    {
        var verifier = Pkce.CreateVerifier();
        var state = Pkce.CreateState();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SignInTimeout);

        IReadOnlyDictionary<string, string> query;
        string redirectUri;
        using (var callback = _callback())
        {
            redirectUri = callback.RedirectUri;
            var wait = callback.WaitAsync(timeout.Token);
            try
            {
                _openBrowser(FrontierOAuth.BuildAuthorizeUrl(_clientId, redirectUri, Pkce.Challenge(verifier), state));
            }
            catch (InvalidOperationException ex)
            {
                throw new FrontierAuthException("Can't open the browser for Frontier's sign-in.", inner: ex);
            }

            try
            {
                query = await wait;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new FrontierAuthException("Frontier's sign-in wasn't finished in time. Try again.");
            }
        }

        if (query.TryGetValue("error", out var error))
        {
            var reason = query.TryGetValue("error_description", out var description) ? description : error;
            throw new FrontierAuthException($"Frontier refused the sign-in: {reason}");
        }

        if (!query.TryGetValue("state", out var returnedState) || returnedState != state)
            throw new FrontierAuthException("Frontier's sign-in answer didn't match this request. Try again.");
        if (!query.TryGetValue("code", out var code) || code.Length == 0)
            throw new FrontierAuthException("Frontier's sign-in answer had no code. Try again.");

        var tokens = await _api.ExchangeCodeAsync(code, verifier, redirectUri, cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            Set(tokens);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void SignOut()
    {
        _gate.Wait();
        try
        {
            Clear();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string?> GetAccessTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        var current = _tokens;
        if (current is null)
            return null;
        if (!forceRefresh && current.ExpiresAt - RefreshMargin > _time.GetUtcNow())
            return current.AccessToken;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var tokens = _tokens;
            if (tokens is null)
                return null;

            // Another caller refreshed while this one waited
            if (!ReferenceEquals(tokens, current) && tokens.ExpiresAt - RefreshMargin > _time.GetUtcNow())
                return tokens.AccessToken;

            try
            {
                var fresh = await _api.RefreshAsync(tokens.RefreshToken, cancellationToken);
                Set(fresh with { Commander = tokens.Commander });
                return fresh.AccessToken;
            }
            catch (FrontierAuthException ex) when (ex.SignInAgain)
            {
                Trace.WriteLine($"Market Connector: Frontier sign-in expired: {ex.Message}");
                Clear();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void SetCommander(string commander)
    {
        _gate.Wait();
        try
        {
            if (_tokens is not { } tokens || tokens.Commander == commander)
                return;
            Set(tokens with { Commander = commander });
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Set(FrontierTokens tokens)
    {
        _tokens = tokens;
        try
        {
            _store.Save(tokens);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still signed in for this run
            Trace.WriteLine($"Market Connector: can't save the Frontier sign-in: {ex.Message}");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Clear()
    {
        if (_tokens is null)
            return;
        _tokens = null;
        _store.Delete();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
