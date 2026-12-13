using System.Globalization;

namespace ED.Assistant.Plugins.TradeRoute.ViewModels;

/// <summary>Counted and formatted texts of the Trade route page.</summary>
public static class TradeTexts
{
    /// <summary>"18,306".</summary>
    internal static string Count(long count) => count.ToString("#,0", CultureInfo.InvariantCulture);

    /// <summary>"16.13".</summary>
    internal static string LightYears(double distance) => distance.ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>"1 loop", "10 loops".</summary>
    internal static string Loops(int count) => count == 1 ? "1 loop" : Count(count) + " loops";

    /// <summary>"1 hop", "3 hops".</summary>
    internal static string Hops(int count) => count == 1 ? "1 hop" : Count(count) + " hops";

    /// <summary>"just now", "5 minutes ago", "4 hours ago", "1 day ago"; "unknown" when Spansh didn't say.</summary>
    internal static string Age(DateTimeOffset? updated, DateTimeOffset now)
    {
        if (updated is not { } at)
            return "unknown";

        var age = now - at;
        if (age < TimeSpan.FromMinutes(1))
            return "just now";
        if (age < TimeSpan.FromHours(1))
            return Ago((int)age.TotalMinutes, "minute");
        if (age < TimeSpan.FromDays(1))
            return Ago((int)age.TotalHours, "hour");
        if (age < TimeSpan.FromDays(30))
            return Ago((int)age.TotalDays, "day");
        if (age < TimeSpan.FromDays(365))
            return Ago((int)(age.TotalDays / 30), "month");
        return Ago((int)(age.TotalDays / 365), "year");
    }

    private static string Ago(int count, string unit) => count == 1 ? $"1 {unit} ago" : $"{Count(count)} {unit}s ago";
}
