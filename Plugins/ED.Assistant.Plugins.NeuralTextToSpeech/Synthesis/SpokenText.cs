using System.Text;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;

/// <summary>
/// Rewrites an announcement into words a lexicon-only voice can say. sherpa-onnx 2 dropped eSpeak:
/// Piper and Kokoro skip any word missing from the lexicon without a sound, so a {system} such as
/// "Byeia Aod FF-R d4-50", a {body} "body 4 d" or a {gravity} "2.4 g" came out partly or fully silent.
/// <list type="bullet">
/// <item>Numbers become words: "2.4" → "two point four", "1,500" → "one thousand five hundred".</item>
/// <item>Codes are split: "d4-50" → "d 4 50", then each part is said.</item>
/// <item>A word the lexicon lacks is built from words it knows ("Aurasus" → "aura sus"),
/// otherwise spelled letter by letter ("FF" → "ef ef").</item>
/// </list>
/// One pass, no regex; known words and punctuation are kept as they are.
/// </summary>
internal static class SpokenText
{
    // Longer words are rarely names worth splitting, and keep the split search short
    private const int MaxSplitLength = 24;

    private static readonly string[] Ones =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten",
        "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"
    ];

    private static readonly string[] Tens =
        ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static readonly (long Value, string Name)[] Scales =
        [(1_000_000_000_000, "trillion"), (1_000_000_000, "billion"), (1_000_000, "million"), (1_000, "thousand")];

    public static string Normalize(string text, Lexicon lexicon)
    {
        if (string.IsNullOrEmpty(text))
            return text;

        var builder = new StringBuilder(text.Length + 16);
        var span = text.AsSpan();
        var i = 0;

        while (i < span.Length)
        {
            var c = span[i];

            if (char.IsAsciiDigit(c))
            {
                var end = NumberEnd(span, i);
                Separate(builder);
                AppendNumber(builder, span[i..end]);
                i = end;
                continue;
            }

            if (char.IsLetter(c))
            {
                var end = WordEnd(span, i);
                Separate(builder);
                AppendWord(builder, span[i..end], lexicon);
                i = end;
                continue;
            }

            // "FF-R", "d4-50": the hyphen only joins the parts of a code
            if (c == '-' && i > 0 && i + 1 < span.Length
                && char.IsLetterOrDigit(span[i - 1]) && char.IsLetterOrDigit(span[i + 1]))
            {
                builder.Append(' ');
                i++;
                continue;
            }

            builder.Append(c);
            i++;
        }

        return builder.ToString();
    }

    /// <summary>"forty two", "one thousand five hundred", "one million two hundred thousand".</summary>
    internal static string NumberToWords(long value)
    {
        var builder = new StringBuilder();
        AppendInteger(builder, value);
        return builder.ToString();
    }

    // Digits, "1,500" thousands groups and one ".5" decimal part
    private static int NumberEnd(ReadOnlySpan<char> span, int start)
    {
        var i = start;
        while (i < span.Length && char.IsAsciiDigit(span[i]))
            i++;

        // A comma is a thousands separator only before exactly three digits
        while (i < span.Length && span[i] == ',' && IsDigits(span, i + 1, 3)
               && (i + 4 >= span.Length || !char.IsAsciiDigit(span[i + 4])))
        {
            i += 4;
        }

        if (i + 1 < span.Length && span[i] == '.' && char.IsAsciiDigit(span[i + 1]))
        {
            i++;
            while (i < span.Length && char.IsAsciiDigit(span[i]))
                i++;
        }

        return i;
    }

    private static bool IsDigits(ReadOnlySpan<char> span, int start, int count)
    {
        if (start + count > span.Length)
            return false;

        for (var i = start; i < start + count; i++)
        {
            if (!char.IsAsciiDigit(span[i]))
                return false;
        }

        return true;
    }

    // Letters, with one inner apostrophe: "commander's"
    private static int WordEnd(ReadOnlySpan<char> span, int start)
    {
        var i = start;
        while (i < span.Length && char.IsLetter(span[i]))
            i++;

        if (i + 1 < span.Length && span[i] == '\'' && char.IsLetter(span[i + 1]))
        {
            i++;
            while (i < span.Length && char.IsLetter(span[i]))
                i++;
        }

        return i;
    }

    private static void AppendNumber(StringBuilder builder, ReadOnlySpan<char> number)
    {
        var dot = number.IndexOf('.');
        var whole = dot < 0 ? number : number[..dot];
        if (whole.Length > 32)
        {
            AppendDigits(builder, whole);
            return;
        }

        // "007" or too long to be a count: digit by digit
        Span<char> digits = stackalloc char[whole.Length];
        var length = 0;
        foreach (var c in whole)
        {
            if (c != ',')
                digits[length++] = c;
        }

        digits = digits[..length];
        if ((digits.Length > 1 && digits[0] == '0') || digits.Length > 15 || !long.TryParse(digits, out var value))
            AppendDigits(builder, digits);
        else
            AppendInteger(builder, value);

        if (dot >= 0)
        {
            builder.Append(" point ");
            AppendDigits(builder, number[(dot + 1)..]);
        }
    }

    private static void AppendDigits(StringBuilder builder, ReadOnlySpan<char> digits)
    {
        var first = true;
        foreach (var c in digits)
        {
            if (!char.IsAsciiDigit(c))
                continue;

            if (!first)
                builder.Append(' ');
            builder.Append(Ones[c - '0']);
            first = false;
        }
    }

    private static void AppendInteger(StringBuilder builder, long value)
    {
        if (value < 1000)
        {
            AppendBelowThousand(builder, (int)value);
            return;
        }

        var first = true;
        foreach (var (scale, name) in Scales)
        {
            if (value < scale)
                continue;

            if (!first)
                builder.Append(' ');
            AppendInteger(builder, value / scale);
            builder.Append(' ').Append(name);
            value %= scale;
            first = false;
        }

        if (value > 0)
        {
            builder.Append(' ');
            AppendBelowThousand(builder, (int)value);
        }
    }

    private static void AppendBelowThousand(StringBuilder builder, int value)
    {
        if (value >= 100)
        {
            builder.Append(Ones[value / 100]).Append(" hundred");
            value %= 100;
            if (value == 0)
                return;
            builder.Append(' ');
        }

        if (value < 20)
        {
            builder.Append(Ones[value]);
            return;
        }

        builder.Append(Tens[value / 10]);
        if (value % 10 != 0)
            builder.Append(' ').Append(Ones[value % 10]);
    }

    private static void AppendWord(StringBuilder builder, ReadOnlySpan<char> word, Lexicon lexicon)
    {
        if (lexicon.Contains(word))
        {
            builder.Append(word);
            return;
        }

        // "Jameson's": the name without its ending
        var apostrophe = word.IndexOf('\'');
        if (apostrophe > 0)
        {
            AppendWord(builder, word[..apostrophe], lexicon);
            return;
        }

        // Short codes and capitals ("FF", "R", "ZB") are letters, not words
        if (word.Length > 2 && !IsAllUpper(word) && TryAppendPieces(builder, word, lexicon))
            return;

        AppendLetters(builder, word, lexicon);
    }

    private static bool IsAllUpper(ReadOnlySpan<char> word)
    {
        foreach (var c in word)
        {
            if (!char.IsUpper(c))
                return false;
        }

        return true;
    }

    /// <summary>The fewest known words, two letters or more each, that make up <paramref name="word"/>.</summary>
    private static bool TryAppendPieces(StringBuilder builder, ReadOnlySpan<char> word, Lexicon lexicon)
    {
        var n = word.Length;
        if (n > MaxSplitLength)
            return false;

        // pieces[i]: fewest words for the first i letters (0 = none found); start[i]: where the last one begins
        Span<int> pieces = stackalloc int[n + 1];
        Span<int> start = stackalloc int[n + 1];
        pieces.Clear();
        pieces[0] = 0;

        for (var end = 2; end <= n; end++)
        {
            var best = int.MaxValue;
            for (var begin = 0; begin <= end - 2; begin++)
            {
                if (begin > 0 && pieces[begin] == 0)
                    continue;

                var count = pieces[begin] + 1;
                if (count < best && lexicon.Contains(word[begin..end]))
                {
                    best = count;
                    start[end] = begin;
                }
            }

            pieces[end] = best == int.MaxValue ? 0 : best;
        }

        if (pieces[n] == 0)
            return false;

        // Read the pieces back from the end
        Span<int> bounds = stackalloc int[pieces[n] + 1];
        var k = pieces[n];
        bounds[k] = n;
        for (var at = n; at > 0; at = start[at])
            bounds[--k] = start[at];

        for (var p = 0; p < pieces[n]; p++)
        {
            if (p > 0)
                builder.Append(' ');
            builder.Append(word[bounds[p]..bounds[p + 1]]);
        }

        return true;
    }

    private static void AppendLetters(StringBuilder builder, ReadOnlySpan<char> word, Lexicon lexicon)
    {
        var any = false;
        foreach (var c in word)
        {
            var name = lexicon.LetterName(c);
            if (name is null)
                continue;

            if (any)
                builder.Append(' ');
            builder.Append(name);
            any = true;
        }

        // Nothing sayable (another alphabet): leave the word, the model may still know it
        if (!any)
            builder.Append(word);
    }

    // Parts of one code ("d", "4") are said apart
    private static void Separate(StringBuilder builder)
    {
        if (builder.Length > 0 && char.IsLetterOrDigit(builder[^1]))
            builder.Append(' ');
    }
}
