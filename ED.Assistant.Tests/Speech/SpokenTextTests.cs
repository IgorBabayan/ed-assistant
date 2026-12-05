using ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;

namespace ED.Assistant.Tests.Speech;

/// <summary>
/// Neural voices skip any word missing from their lexicon: announcements are rewritten into words they know,
/// so procedural system names, body codes and numbers are said instead of dropped.
/// </summary>
public sealed class SpokenTextTests
{
    private static readonly Lexicon Words = Lexicon.FromWords(
    [
        "undiscovered", "system", "has", "never", "been", "visited", "body", "high", "gravity", "is", "g",
        "bacterium", "aura", "sus", "on",
        "ay", "bee", "dee", "e", "eye", "ef", "are", "oh", "why"
    ]);

    [Fact]
    public void ProceduralSystemName_IsSpelled_NotDropped()
        => Assert.Equal(
            "Undiscovered system. bee why e eye ay ay oh dee ef ef are dee four fifty has never been visited.",
            SpokenText.Normalize("Undiscovered system. Byeia Aod FF-R d4-50 has never been visited.", Words));

    [Fact]
    public void Numbers_AreSaidAsWords()
        => Assert.Equal("High gravity. Body is two point four g.", SpokenText.Normalize("High gravity. Body is 2.4 g.", Words));

    [Fact]
    public void UnknownWord_IsBuiltFromKnownWords()
        => Assert.Equal("Bacterium Aura sus on body four dee", SpokenText.Normalize("Bacterium Aurasus on body 4 d", Words));

    [Theory]
    [InlineData("1,500 metres", "one thousand five hundred metres")]
    [InlineData("007", "zero zero seven")]
    [InlineData("19.01", "nineteen point zero one")]
    [InlineData("1,5", "one,five")]
    public void NumberFormats(string text, string spoken)
        => Assert.Equal(spoken, SpokenText.Normalize(text, Lexicon.Empty));

    [Theory]
    [InlineData(0L, "zero")]
    [InlineData(42L, "forty two")]
    [InlineData(115L, "one hundred fifteen")]
    [InlineData(1_000_005L, "one million five")]
    [InlineData(1_200_000L, "one million two hundred thousand")]
    [InlineData(19_010_000L, "nineteen million ten thousand")]
    [InlineData(2_000_000_000L, "two billion")]
    public void NumberToWords(long value, string words)
        => Assert.Equal(words, SpokenText.NumberToWords(value));

    [Fact]
    public void WithoutAWordList_WordsAreKept_AndOnlyCodesAndNumbersChange()
        => Assert.Equal("Byeia Aod FF R d four fifty.", SpokenText.Normalize("Byeia Aod FF-R d4-50.", Lexicon.Empty));

    [Fact]
    public void KnownText_IsUnchanged()
    {
        const string text = "Undiscovered system. Body has never been visited!";

        Assert.Equal(text, SpokenText.Normalize(text, Words));
        Assert.Equal("", SpokenText.Normalize("", Words));
    }

    [Fact]
    public void Lexicon_ReadsTheFirstColumn_OfEveryFile()
    {
        var dir = Directory.CreateTempSubdirectory("ed-lexicon-").FullName;
        try
        {
            var first = Path.Combine(dir, "lexicon-a.txt");
            var second = Path.Combine(dir, "lexicon-b.txt");
            File.WriteAllLines(first, ["hello HH AH0 L OW1", "world\tW ER1 L D", "", "  spaced S P"]);
            File.WriteAllLines(second, ["hello HH EH1 L OW0", "ef EH1 F"]);

            var lexicon = Lexicon.Load([first, second, Path.Combine(dir, "missing.txt")]);

            Assert.Equal(4, lexicon.Count);
            Assert.True(lexicon.Contains("HELLO"));
            Assert.True(lexicon.Contains("spaced"));
            Assert.False(lexicon.Contains("HH"));
            Assert.Equal("ef", lexicon.LetterName('F'));
            Assert.Null(lexicon.LetterName('Z'));
            Assert.Null(lexicon.LetterName('ж'));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // A word sherpa-onnx drops while loading must not count as known: it would be passed on and skipped
    [Theory]
    [InlineData("hello HH AH0 L OW1", "hello")]
    [InlineData("  spaced\tS P", "spaced")]
    [InlineData("hello || h ə l ˈoʊ", "hello")]
    [InlineData("  Byeia||b aɪ", "Byeia")]
    [InlineData("# comment line", "")]
    [InlineData("#hash h", "")]
    [InlineData("lonely", "")]
    [InlineData("lonely   \r", "")]
    [InlineData("lonely ||  ", "")]
    [InlineData("new york || n uː j ɔː k", "")]
    [InlineData("", "")]
    public void LexiconLine_DefinesAWord_OnlyWhenSherpaLoadsIt(string line, string word)
        => Assert.Equal(word, Lexicon.WordOf(line).ToString());

    [Fact]
    public void Lexicon_SkipsLinesTheModelIgnores_SoTheirWordsAreSpelled()
    {
        var dir = Directory.CreateTempSubdirectory("ed-lexicon-").FullName;
        try
        {
            var path = Path.Combine(dir, "lexicon-us-en.txt");
            File.WriteAllLines(path,
            [
                "# aod a o d", "aod", "new york || n uː j ɔː k", "system || s ˈɪ s t ə m",
                "ay eɪ", "oh oʊ", "dee d iː", "new n uː"
            ]);

            var lexicon = Lexicon.Load([path]);

            Assert.Equal(5, lexicon.Count);
            Assert.False(lexicon.Contains("aod"));
            Assert.False(lexicon.Contains("york"));
            Assert.Equal("system ay oh dee", SpokenText.Normalize("system Aod", lexicon));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void EmptyLexicon_KnowsEveryWord()
    {
        var lexicon = Lexicon.Load([]);

        Assert.True(lexicon.IsEmpty);
        Assert.True(lexicon.Contains("anything"));
    }
}
