using System.Buffers;
using System.IO;
using System.IO.Compression;

namespace ED.Assistant.Plugins;

/// <summary>
/// A plugin package: the zip CI publishes for every plugin, with one folder at its root named after
/// the plugin (= its assembly) and the build output inside: <c>ED.Assistant.Plugins.X/ED.Assistant.Plugins.X.dll</c>.
/// Extraction is defensive: no absolute paths, no "..", no links, a bounded number and size of entries,
/// and every file is created new (never overwritten).
/// </summary>
public static class PluginPackage
{
	public const string Extension = ".zip";
	public const int MaxEntries = 2000;
	public const long MaxTotalBytes = 256L * 1024 * 1024;

	private const int UnixFileTypeMask = 0xF000 << 16;
	private const int UnixSymbolicLink = 0xA000 << 16;

	/// <summary>The plugin's key (its folder and assembly name), validated without extracting anything.</summary>
	/// <exception cref="InvalidDataException">Not a plugin package.</exception>
	public static string ReadKey(string packagePath)
	{
		using var archive = OpenRead(packagePath);
		return ReadKey(archive);
	}

	/// <summary>
	/// Extracts the contents of the package's folder into <paramref name="destination"/>, which must be
	/// missing or empty, and returns the plugin's key.
	/// </summary>
	public static string Extract(string packagePath, string destination, CancellationToken cancellationToken = default)
	{
		using var archive = OpenRead(packagePath);
		var key = ReadKey(archive);

		var root = IOPath.GetFullPath(destination);
		var rootWithSeparator = root.EndsWith(IOPath.DirectorySeparatorChar) ? root : root + IOPath.DirectorySeparatorChar;
		Directory.CreateDirectory(root);

		var prefixLength = key.Length + 1; // "<key>/"
		long total = 0;
		var buffer = ArrayPool<byte>.Shared.Rent(81920);
		try
		{
			foreach (var entry in archive.Entries)
			{
				cancellationToken.ThrowIfCancellationRequested();

				var name = Normalize(entry.FullName);
				if ((entry.ExternalAttributes & UnixFileTypeMask) == UnixSymbolicLink)
					throw new InvalidDataException($"The package contains a link '{entry.FullName}'.");

				var relative = name.Length > prefixLength ? name[prefixLength..] : string.Empty;
				if (relative.Length == 0)
					continue; // the top folder itself

				if (relative.StartsWith('/') || relative.Contains(':', StringComparison.Ordinal)
				    || relative.Split('/').Any(segment => segment is ".." or "."))
					throw new InvalidDataException($"The package contains an unsafe path '{entry.FullName}'.");

				var target = IOPath.GetFullPath(IOPath.Combine(root, relative));
				if (!target.StartsWith(rootWithSeparator, PathComparison))
					throw new InvalidDataException($"The package contains an unsafe path '{entry.FullName}'.");

				if (relative.EndsWith('/'))
				{
					Directory.CreateDirectory(target);
					continue;
				}

				total += entry.Length;
				if (entry.Length < 0 || total > MaxTotalBytes)
					throw new InvalidDataException("The package is too large.");

				Directory.CreateDirectory(IOPath.GetDirectoryName(target)!);
				using var source = entry.Open();
				using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920);
				CopyBounded(source, output, entry.Length, buffer);
			}
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}

		return key;
	}

	/// <summary>Letters, digits, '.', '-' and '_', starting with a letter: a valid folder and assembly name everywhere.</summary>
	public static bool IsValidKey(string? key) =>
		key is { Length: >= 2 and <= 128 }
		&& char.IsAsciiLetter(key[0])
		&& key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

	private static ZipArchive OpenRead(string packagePath)
	{
		try
		{
			return ZipFile.OpenRead(packagePath);
		}
		catch (InvalidDataException ex)
		{
			throw new InvalidDataException("The file is not a plugin package (zip).", ex);
		}
	}

	private static string ReadKey(ZipArchive archive)
	{
		if (archive.Entries.Count > MaxEntries)
			throw new InvalidDataException("The package contains too many files.");

		string? key = null;
		var hasAssembly = false;
		foreach (var entry in archive.Entries)
		{
			var name = Normalize(entry.FullName);
			if (name.Length == 0)
				continue;

			var slash = name.IndexOf('/');
			if (slash <= 0)
				throw new InvalidDataException("The package must contain a single plugin folder at its root.");

			var top = name[..slash];
			if (key is null)
				key = top;
			else if (!string.Equals(key, top, StringComparison.Ordinal))
				throw new InvalidDataException("The package must contain a single plugin folder at its root.");

			hasAssembly |= string.Equals(name, $"{key}/{key}.dll", StringComparison.Ordinal);
		}

		if (key is null)
			throw new InvalidDataException("The package is empty.");

		if (!IsValidKey(key))
			throw new InvalidDataException($"'{key}' is not a valid plugin name.");

		return hasAssembly ? key : throw new InvalidDataException($"The package does not contain {key}/{key}.dll.");
	}

	private static string Normalize(string entryName) => entryName.Replace('\\', '/');

	// The declared length is checked while copying: a crafted entry can't inflate beyond what it announced
	private static void CopyBounded(Stream source, Stream destination, long declared, byte[] buffer)
	{
		long written = 0;
		int read;
		while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
		{
			written += read;
			if (written > declared)
				throw new InvalidDataException("A package entry is larger than declared.");

			destination.Write(buffer, 0, read);
		}
	}

	private static StringComparison PathComparison =>
		OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
