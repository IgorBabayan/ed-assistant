using System.Globalization;

namespace ED.Assistant.Presentation.Helpers.Dashboard;

internal static class RelativeTimeFormatter
{
	/// <summary>"just now", "5 min ago", "3 h ago"; older events show their date and time.</summary>
	public static string Format(DateTime local, DateTime localNow)
	{
		var age = localNow - local;

		if (age < TimeSpan.FromMinutes(1))
			return "just now"; // also covers clock skew: events can't come from the future

		if (age < TimeSpan.FromHours(1))
			return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalMinutes} min ago");

		if (age < TimeSpan.FromDays(1))
			return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalHours} h ago");

		return local.ToString("dd.MM HH:mm", CultureInfo.InvariantCulture);
	}
}
