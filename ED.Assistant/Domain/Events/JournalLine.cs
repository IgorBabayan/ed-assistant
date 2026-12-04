using System.Buffers;
using System.Text;
using System.Text.Json;

namespace ED.Assistant.Domain.Events;

public static class JournalLine
{
    // "event" is the second property of every journal line (after "timestamp"), so the first few
    // hundred characters nearly always answer; Scan, Loadout or Market lines run to kilobytes
    private const int PrefixChars = 256;

    /// <summary>
    /// Reads the top-level event property, including escaped JSON strings. Called for every line
    /// the host reads (the whole history at startup), so short lines and the prefix of long ones
    /// are converted on the stack; the full line goes to a pooled buffer only when the prefix
    /// can't answer.
    /// </summary>
    public static string? ReadEventName(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;

        // UTF-8 takes at most 3 bytes per UTF-16 char; sized to the text, as stack memory is zeroed
        var chars = Math.Min(line.Length, PrefixChars);
        Span<byte> stack = stackalloc byte[chars * 3];
        if (line.Length <= PrefixChars)
        {
            var count = Encoding.UTF8.GetBytes(line, stack);
            return Read(stack[..count], isFinalBlock: true, out _);
        }

        var prefixCount = Encoding.UTF8.GetBytes(line.AsSpan(0, PrefixChars), stack);
        var name = Read(stack[..prefixCount], isFinalBlock: false, out var answered);
        if (answered)
            return name;

        var rented = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(line.Length));
        try
        {
            var count = Encoding.UTF8.GetBytes(line, rented);
            return Read(rented.AsSpan(0, count), isFinalBlock: true, out _);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <param name="answered">
    /// False when the bytes ran out before the answer: the rest of the line is needed.
    /// </param>
    private static string? Read(ReadOnlySpan<byte> utf8, bool isFinalBlock, out bool answered)
    {
        answered = false;
        try
        {
            var reader = new Utf8JsonReader(utf8, isFinalBlock, default);
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1)
                    continue;

                if (reader.ValueTextEquals("event"u8))
                {
                    if (!reader.Read())
                        return null;
                    answered = true;
                    return reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                }

                // A nested object or array cut by the end of the prefix
                if (!reader.TrySkip())
                    return null;
            }

            // Every byte read without an "event" property
            answered = isFinalBlock;
        }
        catch (JsonException)
        {
            // Invalid before the end of the bytes: invalid whatever follows
            answered = true;
        }
        catch (InvalidOperationException)
        {
            answered = true;
        }

        return null;
    }
}
