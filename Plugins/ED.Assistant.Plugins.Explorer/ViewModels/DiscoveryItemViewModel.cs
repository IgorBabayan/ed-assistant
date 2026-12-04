using System.Globalization;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Services;
using Material.Icons;

namespace ED.Assistant.Plugins.Explorer.ViewModels;

/// <summary>A row of the discovery log.</summary>
public sealed class DiscoveryItemViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Detail { get; init; } = string.Empty;

    /// <summary>"Byeia Aod FV-G b24-2", or "Byeia Aod FV-G b24-2 · Inner Orion Spur" for a codex entry.</summary>
    public string Where { get; init; } = string.Empty;

    public string Date { get; init; } = string.Empty;
    public string KindText { get; init; } = string.Empty;
    public MaterialIconKind Icon { get; init; }
    public bool IsCodex { get; init; }

    /// <summary>Codex vouchers; empty for bodies (their value is in the Explorer page until sold).</summary>
    public string Value { get; init; } = string.Empty;

    public static DiscoveryItemViewModel From(ExplorerDiscovery discovery) => new()
    {
        Name = discovery.Name,
        Detail = discovery.Detail,
        Where = discovery.Region.Length == 0 || discovery.StarSystem.Length == 0
            ? discovery.StarSystem.Length == 0 ? discovery.Region : discovery.StarSystem
            : $"{discovery.StarSystem} · {discovery.Region}",
        // SQLite returns Kind=Unspecified; journal timestamps are UTC
        Date = DateTime.SpecifyKind(discovery.Date, DateTimeKind.Utc)
            .ToLocalTime()
            .ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture),
        KindText = DiscoveryQuery.Title(discovery.Kind),
        Icon = DiscoveryQuery.Icon(discovery.Kind),
        IsCodex = discovery.Kind == DiscoveryKind.Codex,
        Value = discovery.Value > 0 ? Formatting.Credits(discovery.Value) : string.Empty
    };
}
