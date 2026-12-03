using ED.Assistant.Presentation.ViewModels.Dashboard;

namespace ED.Assistant.Presentation.Controls;

/// <summary>
/// What a click-to-copy text puts on the clipboard. Kept apart from the control so it is
/// testable without a UI thread or a platform clipboard.
/// </summary>
public static class ClipboardText
{
	/// <summary>Placeholders ("—", empty) are not worth copying, so they don't look like links either.</summary>
	public static bool IsCopyable(string? text)
		=> !string.IsNullOrWhiteSpace(text) && !string.Equals(text.Trim(), DashboardSummary.Missing, StringComparison.Ordinal);

	/// <summary>Copies the trimmed text through <paramref name="setText"/>; false when there is nothing to copy.</summary>
	public static async Task<bool> TryCopyAsync(string? text, Func<string, Task> setText)
	{
		ArgumentNullException.ThrowIfNull(setText);

		if (!IsCopyable(text))
			return false;

		await setText(text!.Trim());
		return true;
	}
}
