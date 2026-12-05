using System.Diagnostics;

namespace ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;

/// <summary>
/// The words a voice model can pronounce: the first column of its <c>lexicon*.txt</c> files.
/// sherpa-onnx 2 has no eSpeak fallback and silently skips any other word, so <see cref="SpokenText"/>
/// rewrites announcements into these words first. Lookups take a span: no string is allocated per check.
/// </summary>
internal sealed class Lexicon
{
    // How each letter is spelled out, best first: the first one the lexicon knows is used
    private static readonly string[][] LetterNames =
    [
        ["ay", "a"], ["bee", "b"], ["see", "c"], ["dee", "d"], ["e", "ee"], ["ef", "f"], ["gee", "g"],
        ["aitch", "h"], ["eye", "i"], ["jay", "j"], ["kay", "k"], ["el", "l"], ["em", "m"], ["en", "n"],
        ["oh", "o"], ["pee", "p"], ["queue", "q"], ["are", "r"], ["ess", "s"], ["tee", "t"], ["you", "u"],
        ["vee", "v"], ["w", "double you"], ["ex", "x"], ["why", "y"], ["zee", "zed", "z"]
    ];

    // After LetterNames: static fields are set in the order they are written
    /// <summary>No word list: the text is passed on as it is.</summary>
    public static Lexicon Empty { get; } = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

    private readonly HashSet<string> _words;
    private readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> _lookup;
    private readonly string?[] _letters;

    internal Lexicon(HashSet<string> words)
    {
        _words = words;
        _lookup = words.GetAlternateLookup<ReadOnlySpan<char>>();
        _letters = new string?[LetterNames.Length];
        for (var i = 0; i < LetterNames.Length; i++)
            _letters[i] = LetterNames[i].FirstOrDefault(name => name.Split(' ').All(words.Contains));
    }

    /// <summary>Without any word nothing can be checked: every word is taken as known.</summary>
    public bool IsEmpty => _words.Count == 0;

    public int Count => _words.Count;

    public bool Contains(ReadOnlySpan<char> word) => IsEmpty || _lookup.Contains(word);

    /// <summary>The spoken name of an ASCII letter ("F" → "ef"), or null when the lexicon has none.</summary>
    public string? LetterName(char letter)
    {
        var index = char.ToLowerInvariant(letter) - 'a';
        return (uint)index < (uint)_letters.Length ? _letters[index] : null;
    }

    public static Lexicon FromWords(IEnumerable<string> words) => new(new HashSet<string>(words, StringComparer.OrdinalIgnoreCase));

    /// <summary>Reads the words of <paramref name="paths"/>. Never throws: an unreadable file adds nothing.</summary>
    public static Lexicon Load(IReadOnlyList<string> paths)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lookup = words.GetAlternateLookup<ReadOnlySpan<char>>();

        foreach (var path in paths)
        {
            try
            {
                foreach (var line in File.ReadLines(path))
                {
                    var word = WordOf(line);
                    if (!word.IsEmpty)
                        lookup.Add(word); // allocates only for new words
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine($"Neural TTS: can't read the lexicon {path}: {ex.Message}");
            }
        }

        return words.Count == 0 ? Empty : new Lexicon(words);
    }

    /// <summary>
    /// The single word a lexicon line defines, or empty. Mirrors sherpa-onnx's <c>ParseLexiconFile</c>, so a
    /// word counts as known only when the model can really say it: a "#" comment, a line without phonemes
    /// and a several-word phrase ("new york || …") add nothing. Both "word p h o n e s" and
    /// "word || p h o n e s" lines are read.
    /// </summary>
    internal static ReadOnlySpan<char> WordOf(string line)
    {
        // sherpa-onnx checks the very first character, before any trimming
        if (line.Length == 0 || line[0] == '#')
            return default;

        var span = line.AsSpan();
        var separator = span.IndexOf("||", StringComparison.Ordinal);
        if (separator >= 0)
        {
            var key = span[..separator].Trim();
            return span[(separator + 2)..].IsWhiteSpace() || WhiteSpaceAt(key) >= 0 ? default : key;
        }

        span = span.TrimStart();
        var end = WhiteSpaceAt(span);
        return end < 0 || span[end..].IsWhiteSpace() ? default : span[..end];
    }

    private static int WhiteSpaceAt(ReadOnlySpan<char> span)
    {
        for (var i = 0; i < span.Length; i++)
        {
            if (char.IsWhiteSpace(span[i]))
                return i;
        }

        return -1;
    }
}
