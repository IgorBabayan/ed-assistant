using System.Globalization;

namespace ED.Assistant.Plugins.WindowsTextToSpeech;

// Kept apart from the Windows-only engine: pure parsing, testable on every OS
internal static class SapiLanguage
{
    /// <summary>SAPI's Language attribute is a hex LCID, optionally a list ("409;9").</summary>
    internal static string? ToCulture(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return null;

        var first = language.Split(';', 2)[0].Trim();
        if (!int.TryParse(first, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var lcid) || lcid <= 0)
            return null;

        try
        {
            return CultureInfo.GetCultureInfo(lcid).Name;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }
}
