using System.IO.Compression;
using System.Text;

namespace ED.Assistant.Tests.Plugins;

/// <summary>Builds plugin packages (zips) the way CI does: one folder named after the plugin.</summary>
internal static class PluginTestFiles
{
    public const string Key = "ED.Assistant.Plugins.Sample";

    /// <param name="entries">Entry name → content; null content makes a directory entry.</param>
    public static string CreateZip(string directory, IReadOnlyDictionary<string, string?> entries, string fileName = "plugin.zip")
    {
        var path = Path.Combine(directory, fileName);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = archive.CreateEntry(name);
            if (content is null)
                continue;

            using var stream = entry.Open();
            stream.Write(Encoding.UTF8.GetBytes(content));
        }

        return path;
    }

    /// <summary>A valid package of <see cref="Key"/> with a marker file holding <paramref name="marker"/>.</summary>
    public static string CreatePackage(string directory, string marker = "v1", string key = Key, string fileName = "plugin.zip")
        => CreateZip(directory, new Dictionary<string, string?>
        {
            [$"{key}/"] = null,
            [$"{key}/{key}.dll"] = "not a real assembly",
            [$"{key}/addon.json"] = "{ \"id\": \"sample\", \"tables\": [] }",
            [$"{key}/marker.txt"] = marker
        }, fileName);

    /// <summary>An installed plugin folder, as Discover expects it.</summary>
    public static string CreateInstalledPlugin(string root, string marker = "installed", string key = Key)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, key)).FullName;
        File.WriteAllText(Path.Combine(directory, key + ".dll"), "not a real assembly");
        File.WriteAllText(Path.Combine(directory, "marker.txt"), marker);
        return directory;
    }
}
