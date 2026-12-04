using System.Diagnostics;
using System.Text.Json;

namespace ED.Assistant.Plugins.MarketConnector.Frontier;

/// <summary>Where the Frontier sign-in is kept between runs.</summary>
internal interface IFrontierTokenStore
{
    FrontierTokens? Load();
    void Save(FrontierTokens tokens);
    void Delete();
}

/// <summary>
/// A JSON file in the plugin's data folder (deleted with the addon's data). On Linux and macOS only
/// the user can read it; on Windows the profile folder already is the user's own.
/// </summary>
internal sealed class FrontierTokenStore(string path) : IFrontierTokenStore
{
    public const string FileName = "frontier-auth.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public FrontierTokenStore(IPluginContext context) : this(Path.Combine(context.DataDirectory, FileName)) { }

    public FrontierTokens? Load()
    {
        try
        {
            if (!File.Exists(path))
                return null;
            var tokens = JsonSerializer.Deserialize<FrontierTokens>(File.ReadAllText(path), Options);
            return tokens is { AccessToken.Length: > 0, RefreshToken.Length: > 0 } ? tokens : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.WriteLine($"Market Connector: can't read the Frontier sign-in: {ex.Message}");
            return null;
        }
    }

    public void Save(FrontierTokens tokens)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        using (var stream = OperatingSystem.IsWindows()
                   ? new FileStream(temp, FileMode.Create, FileAccess.Write)
                   : new FileStream(temp, new FileStreamOptions
                   {
                       Mode = FileMode.Create,
                       Access = FileAccess.Write,
                       UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
                   }))
        {
            JsonSerializer.Serialize(stream, tokens, Options);
        }

        File.Move(temp, path, overwrite: true);
    }

    public void Delete()
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"Market Connector: can't delete the Frontier sign-in: {ex.Message}");
        }
    }
}
