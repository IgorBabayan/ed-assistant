using ED.Assistant.Plugins.Explorer.Data;
using Material.Icons;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Plugins.Explorer.Services;

/// <summary>The Discoveries page's filters, written so SQLite runs them (search, kind, newest first, paging).</summary>
public static class DiscoveryQuery
{
    public static IReadOnlyList<DiscoveryKind> Kinds { get; } =
        [DiscoveryKind.FirstDiscovery, DiscoveryKind.FirstMapped, DiscoveryKind.FirstFootfall, DiscoveryKind.Codex];

    public static string Title(DiscoveryKind? kind) => kind switch
    {
        null => "All",
        DiscoveryKind.FirstDiscovery => "First discovered",
        DiscoveryKind.FirstMapped => "First mapped",
        DiscoveryKind.FirstFootfall => "First footfall",
        DiscoveryKind.Codex => "Codex entries",
        _ => kind.Value.ToString()
    };

    public static MaterialIconKind Icon(DiscoveryKind? kind) => kind switch
    {
        null => MaterialIconKind.FormatListBulleted,
        DiscoveryKind.FirstDiscovery => MaterialIconKind.StarFourPointsOutline,
        DiscoveryKind.FirstMapped => MaterialIconKind.MapSearchOutline,
        DiscoveryKind.FirstFootfall => MaterialIconKind.ShoePrint,
        DiscoveryKind.Codex => MaterialIconKind.BookOpenVariant,
        _ => MaterialIconKind.HelpCircleOutline
    };

    /// <summary>Search matches the name, the system and the detail ("Earthlike", "Stratum", "Inner Orion").</summary>
    public static IQueryable<ExplorerDiscovery> Filter(IQueryable<ExplorerDiscovery> discoveries, DiscoveryKind? kind, string? search)
    {
        if (kind is { } only)
            discoveries = discoveries.Where(x => x.Kind == only);

        if (!string.IsNullOrWhiteSpace(search))
        {
            // LIKE is case-insensitive in SQLite; the escape keeps % and _ literal
            var pattern = "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            discoveries = discoveries.Where(x =>
                EF.Functions.Like(x.Name, pattern, "\\") ||
                EF.Functions.Like(x.StarSystem, pattern, "\\") ||
                EF.Functions.Like(x.Detail, pattern, "\\") ||
                EF.Functions.Like(x.Region, pattern, "\\"));
        }

        return discoveries;
    }

    // Id breaks ties so pages never overlap
    public static IQueryable<ExplorerDiscovery> Newest(IQueryable<ExplorerDiscovery> discoveries) =>
        discoveries.OrderByDescending(x => x.Date).ThenByDescending(x => x.Id);
}
