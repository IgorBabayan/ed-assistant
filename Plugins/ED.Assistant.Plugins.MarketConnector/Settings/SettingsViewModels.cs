using CommunityToolkit.Mvvm.ComponentModel;
using ED.Assistant.Plugins.MarketConnector.Edsm;
using ED.Assistant.Plugins.MarketConnector.Inara;

namespace ED.Assistant.Plugins.MarketConnector.Settings;

public sealed partial class EddnSettingsViewModel(IPluginSettings<EddnSettings> settings)
    : ObservableObject, IPluginSettingsViewModel
{
    [ObservableProperty] public partial bool SendStationData { get; set; }
    [ObservableProperty] public partial bool SendSystemData { get; set; }
    [ObservableProperty] public partial bool DelayUntilDocked { get; set; }

    public Task LoadAsync(CancellationToken cancellationToken)
    {
        var current = settings.Current;
        SendStationData = current.SendStationData;
        SendSystemData = current.SendSystemData;
        DelayUntilDocked = current.DelayUntilDocked;
        return Task.CompletedTask;
    }

    // "with" keeps fields this page doesn't edit
    public Task SaveAsync(CancellationToken cancellationToken) =>
        settings.SaveAsync(settings.Current with
        {
            SendStationData = SendStationData,
            SendSystemData = SendSystemData,
            DelayUntilDocked = DelayUntilDocked
        }, cancellationToken);
}

public sealed partial class EdsmSettingsViewModel(IPluginSettings<EdsmSettings> settings, IEdsmStatus status)
    : ObservableObject, IPluginSettingsViewModel
{
    [ObservableProperty] public partial bool Enabled { get; set; }
    [ObservableProperty] public partial string? CommanderName { get; set; }
    [ObservableProperty] public partial string? ApiKey { get; set; }

    /// <summary>What the last upload did (or why nothing was sent).</summary>
    [ObservableProperty] public partial string? LastResult { get; private set; }

    public Task LoadAsync(CancellationToken cancellationToken)
    {
        var current = settings.Current;
        Enabled = current.Enabled;
        CommanderName = current.CommanderName;
        ApiKey = current.ApiKey;
        LastResult = status.LastResult;
        return Task.CompletedTask;
    }

    public string? Validate() => Enabled switch
    {
        true when string.IsNullOrWhiteSpace(CommanderName) => "Commander name is required",
        true when string.IsNullOrWhiteSpace(ApiKey) => "API key is required",
        _ => null
    };

    public Task SaveAsync(CancellationToken cancellationToken) =>
        settings.SaveAsync(settings.Current with
        {
            Enabled = Enabled,
            CommanderName = CommanderName?.Trim(),
            ApiKey = ApiKey?.Trim()
        }, cancellationToken);
}

public sealed partial class InaraSettingsViewModel(IPluginSettings<InaraSettings> settings, IInaraStatus status)
    : ObservableObject, IPluginSettingsViewModel
{
    [ObservableProperty] public partial bool Enabled { get; set; }
    [ObservableProperty] public partial string? ApiKey { get; set; }

    /// <summary>What the last upload did (or why nothing was sent).</summary>
    [ObservableProperty] public partial string? LastResult { get; private set; }

    public Task LoadAsync(CancellationToken cancellationToken)
    {
        var current = settings.Current;
        Enabled = current.Enabled;
        ApiKey = current.ApiKey;
        LastResult = status.LastResult;
        return Task.CompletedTask;
    }

    public string? Validate() => Enabled && string.IsNullOrWhiteSpace(ApiKey) ? "Inara API key is required" : null;

    public Task SaveAsync(CancellationToken cancellationToken) =>
        settings.SaveAsync(settings.Current with
        {
            Enabled = Enabled,
            ApiKey = ApiKey?.Trim()
        }, cancellationToken);
}
