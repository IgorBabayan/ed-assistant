using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using ED.Assistant.Presentation.Helpers.Journal;
using Material.Icons;

namespace ED.Assistant.Presentation.ViewModels.Journal;

/// <summary>
/// One journal line. Name, time, group and summary are read once, off the UI thread, when the line
/// arrives; the metadata table and the indented JSON only when the line is selected.
/// </summary>
public sealed class JournalEntryViewModel
{
    private static readonly JsonSerializerOptions IndentedOptions = new()
    {
        WriteIndented = true,
        // keep localised names ("Sagittarius A*", Cyrillic, etc.) readable instead of \uXXXX
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public JournalEntryViewModel(JournalLogEntry entry)
    {
        Sequence = entry.Sequence;
        RawLine = entry.RawLine;

        try
        {
            using var document = JsonDocument.Parse(entry.RawLine);
            var root = document.RootElement;

            EventName = root.ValueKind == JsonValueKind.Object &&
                        root.TryGetProperty("event", out var name) && name.ValueKind == JsonValueKind.String
                ? name.GetString() ?? "Unknown"
                : "Unknown";

            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("timestamp", out var time) && time.ValueKind == JsonValueKind.String)
            {
                TimestampText = time.GetString() ?? string.Empty;
                if (DateTime.TryParse(TimestampText, CultureInfo.InvariantCulture,
                        DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
                    Timestamp = parsed;
            }

            Summary = JournalSummary.Describe(EventName, root);
        }
        catch (JsonException)
        {
            // A line the game was still writing, or not JSON at all: shown as it is
            EventName = "Unknown";
            Summary = entry.RawLine;
        }

        Category = JournalCategories.Of(EventName);
        Icon = JournalCategories.EventIcon(EventName);
    }

    public long Sequence { get; }

    public string RawLine { get; }

    public string EventName { get; }

    /// <summary>The journal's own text, "2026-12-01T12:30:23Z".</summary>
    public string TimestampText { get; } = string.Empty;

    /// <summary>UTC; null when the line has no readable time.</summary>
    public DateTime? Timestamp { get; }

    public string Summary { get; } = string.Empty;

    /// <summary>A <see cref="JournalCategories"/> key: the chip it counts in and the colour of its pill.</summary>
    public string Category { get; }

    public MaterialIconKind Icon { get; }

    /// <summary>Top-level values of the event, for the details panel.</summary>
    public IReadOnlyList<JournalField> Metadata => field ??= ReadMetadata(RawLine);

    public string FormattedJson => field ??= Format(RawLine);

    private static IReadOnlyList<JournalField> ReadMetadata(string rawLine)
    {
        try
        {
            using var document = JsonDocument.Parse(rawLine);
            return JournalSummary.Metadata(document.RootElement);
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Format(string rawLine)
    {
        try
        {
            using var document = JsonDocument.Parse(rawLine);
            return JsonSerializer.Serialize(document.RootElement, IndentedOptions);
        }
        catch (JsonException)
        {
            return rawLine;
        }
    }
}
