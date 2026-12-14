using System.IO;
using Avalonia.Platform.Storage;
using ED.Assistant.Extensions;

namespace ED.Assistant.Application.Dialog;

internal class FolderPickerService : IFolderPickerService
{
	public async Task<string?> PickFolderAsync(string title, Window? owner = null, string? startFolder = null)
	{
		var windowOwner = owner ?? Utils.GetMainWindow();
		var storage = windowOwner.StorageProvider;
		
		using var startLocation = await TryGetFolderAsync(storage, startFolder);
		
		var folders = await windowOwner.StorageProvider.OpenFolderPickerAsync(
			new FolderPickerOpenOptions
			{
				Title = title,
				AllowMultiple = false,
				SuggestedStartLocation = startLocation
			});

		try
		{
			return folders.Count > 0 ? ToLocalFolder(folders[0].TryGetLocalPath()) : null;
		}
		finally
		{
			foreach (var folder in folders)
				folder.Dispose();
		}
	}
	
	public async Task<string?> PickFileAsync(string title, IReadOnlyList<string> patterns, Window? owner = null)
	{
		var windowOwner = owner ?? Utils.GetMainWindow();
		var files = await windowOwner.StorageProvider.OpenFilePickerAsync(
			new FilePickerOpenOptions
			{
				Title = title,
				AllowMultiple = false,
				FileTypeFilter = [new FilePickerFileType(string.Join(", ", patterns)) { Patterns = patterns }]
			});

		try
		{
			return files.Count > 0 ? files[0].TryGetLocalPath() : null;
		}
		finally
		{
			foreach (var file in files)
				file.Dispose();
		}
	}

	/// <summary>
	/// The picked folder as a plain path. Linux file choosers answer over the desktop portal with file URIs;
	/// one still escaped ("Saved%20Games", the Proton prefix's journal folder has spaces) or still a
	/// file:// URI is turned into the folder it names, when that folder exists and the path as given doesn't.
	/// </summary>
	internal static string? ToLocalFolder(string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || Directory.Exists(path))
			return path;

		try
		{
			// Only a real file:// URI goes through Uri: on Linux a plain "/home/..." parses as one too,
			// but keeps its escapes
			var local = path.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
			            && Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile
				? uri.LocalPath
				: Uri.UnescapeDataString(path);
			return Directory.Exists(local) ? local : path;
		}
		catch (Exception)
		{
			return path;
		}
	}

	private static async Task<IStorageFolder?> TryGetFolderAsync(IStorageProvider storage, string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
			return null;

		try
		{
			return await storage.TryGetFolderFromPathAsync(path);
		}
		catch (Exception)
		{
			return null;
		}
	}
}
