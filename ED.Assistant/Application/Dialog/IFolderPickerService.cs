namespace ED.Assistant.Application.Dialog;

public interface IFolderPickerService
{
	Task<string?> PickFolderAsync(string title, Window? owner = null, string? startFolder = null);

	/// <param name="patterns">Glob patterns of the files to offer, e.g. <c>*.zip</c>.</param>
	Task<string?> PickFileAsync(string title, IReadOnlyList<string> patterns, Window? owner = null);
}
