using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ED.Assistant.Plugins.MarketConnector.Frontier;
using ED.Assistant.Plugins.MarketConnector.Services;

namespace ED.Assistant.Plugins.MarketConnector.Settings;

/// <summary>
/// Settings → Frontier, EDMC's account link: signing in happens at once in the browser (Save isn't
/// needed), and the last docking's upload is shown. Nothing here is saved by the dialog.
/// </summary>
public sealed partial class FrontierSettingsViewModel(IFrontierSession session, ICapiClient capi, IStationDataStatus status)
    : ObservableObject, IPluginSettingsViewModel
{
    internal const string SignedOutText =
        "Not signed in. Sign in with the account you play on to send the market, outfitting and shipyard " +
        "of every station you dock at to EDDN, as EDMC does.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignOutCommand))]
    public partial bool IsSignedIn { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    [NotifyCanExecuteChangedFor(nameof(SignOutCommand))]
    public partial bool IsBusy { get; private set; }

    [ObservableProperty]
    public partial string AccountText { get; private set; } = SignedOutText;

    [ObservableProperty]
    public partial string? ErrorText { get; private set; }

    [ObservableProperty]
    public partial string? LastResult { get; private set; }

    public Task LoadAsync(CancellationToken cancellationToken)
    {
        Refresh();
        return Task.CompletedTask;
    }

    public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private bool CanSignIn() => !IsBusy && !IsSignedIn;

    private bool CanSignOut() => !IsBusy && IsSignedIn;

    /// <summary>Opens Frontier's page in the browser; SignInCancelCommand stops waiting for it.</summary>
    [RelayCommand(CanExecute = nameof(CanSignIn), IncludeCancelCommand = true)]
    private async Task SignIn(CancellationToken cancellationToken)
    {
        IsBusy = true;
        ErrorText = null;
        AccountText = "Waiting for you to sign in to Frontier in the browser…";
        try
        {
            await session.SignInAsync(cancellationToken);
            await ReadCommanderAsync(cancellationToken);
        }
        catch (FrontierAuthException ex)
        {
            ErrorText = ex.Message;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
    }

    [RelayCommand(CanExecute = nameof(CanSignOut))]
    private void SignOut()
    {
        session.SignOut();
        ErrorText = null;
        Refresh();
    }

    /// <summary>Shows which commander the account is; the docking service would read it on the first dock anyway.</summary>
    private async Task ReadCommanderAsync(CancellationToken cancellationToken)
    {
        try
        {
            if ((string?)(await capi.GetAsync(Galaxy.Live, CapiClient.Profile, cancellationToken))?["commander"]?["name"] is { Length: > 0 } name)
                session.SetCommander(name);
        }
        catch (Exception ex) when (ex is CapiException or FrontierAuthException)
        {
            Trace.WriteLine($"Market Connector: can't read the commander after sign-in: {ex.Message}");
        }
    }

    private void Refresh()
    {
        IsSignedIn = session.IsSignedIn;
        AccountText = !IsSignedIn ? SignedOutText
            : session.Commander is { } commander ? $"Signed in to Frontier as CMDR {commander}."
            : "Signed in to Frontier.";
        LastResult = status.LastResult;
    }
}
