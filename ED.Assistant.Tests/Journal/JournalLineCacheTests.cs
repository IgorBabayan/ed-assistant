using System.IO.Compression;
using System.Text;
using ED.Assistant.Application.State;
using ED.Assistant.Application.Storage;

namespace ED.Assistant.Tests.Journal;

/// <summary>The cache of journal lines kept between starts.</summary>
public sealed class JournalLineCacheTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-cache-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string CachePath => Path.Combine(_folder.FullName, JournalLineCache.FileName);

    private JournalLineCache Cache(params string[] events) =>
        new(CachePath, new HashSet<string>(events, StringComparer.OrdinalIgnoreCase));

    private static readonly JournalLineCache.Entry[] Entries =
    [
        new("Journal.2026-12-01T100000.01.log", 1234, 638_000_000_000_000_000, 40,
            ["""{"timestamp":"2026-12-01T10:00:00Z","event":"Rank","Combat":3}""", """{"event":"Location","StarSystem":"Sol"}"""]),
        new("Journal.2026-12-02T100000.01.log", 99, 638_000_000_100_000_000, 3, [])
    ];

    [Fact]
    public void SavedEntries_LoadBack()
    {
        Cache("Rank", "Location").Save(Entries);

        var loaded = Cache("Location", "Rank").Load(); // order of the events doesn't matter

        Assert.Equal(2, loaded.Count);
        foreach (var entry in Entries)
        {
            var back = loaded[entry.Name];
            Assert.Equal((entry.Length, entry.LastWriteTicks, entry.LineCount), (back.Length, back.LastWriteTicks, back.LineCount));
            Assert.Equal(entry.Lines, back.Lines);
        }
    }

    [Fact]
    public void OtherListenedEvents_StartOver()
    {
        Cache("Rank").Save(Entries);

        Assert.Empty(Cache("Rank", "Docked").Load());
    }

    [Fact]
    public void MissingFile_IsEmpty() => Assert.Empty(Cache("Rank").Load());

    [Fact]
    public void NotGzip_IsEmpty()
    {
        File.WriteAllText(CachePath, "not a cache");

        Assert.Empty(Cache("Rank").Load());
    }

    [Fact]
    public void CutShort_IsEmpty()
    {
        var cache = Cache("Rank");
        var header = $"EDJC 1 {JournalLineCache.Hash(new HashSet<string> { "Rank" })}";
        using (var gzip = new GZipStream(File.Create(CachePath), CompressionLevel.Fastest))
        {
            // Says 2 kept lines, has 1
            var bytes = Encoding.UTF8.GetBytes($"{header}\nF\tJournal.a.log\t1\t2\t3\t2\n{{\"event\":\"Rank\"}}\n");
            gzip.Write(bytes);
        }

        Assert.Empty(cache.Load());
    }

    [Fact]
    public void Keeps_OnlyListenedEvents()
    {
        var cache = Cache("Rank");

        Assert.True(cache.Keeps("""{"timestamp":"2026-12-01T10:00:00Z","event":"rank","Combat":3}"""));
        Assert.False(cache.Keeps("""{"timestamp":"2026-12-01T10:00:00Z","event":"Music"}"""));
        Assert.False(cache.Keeps("not json"));
    }

    [Fact]
    public void Entry_MatchesOnlyAnUnchangedFile()
    {
        var path = Path.Combine(_folder.FullName, "Journal.x.log");
        File.WriteAllText(path, "abc\n");
        var info = new FileInfo(path);
        var entry = new JournalLineCache.Entry(info.Name, info.Length, info.LastWriteTimeUtc.Ticks, 1, []);

        Assert.True(entry.Matches(info));
        File.AppendAllText(path, "def\n");
        Assert.False(entry.Matches(new FileInfo(path)));
    }

    [Fact]
    public void ApplierEvents_AreListed()
    {
        Assert.Contains("Rank", JournalStateApplier.SubscribedEvents);
        Assert.Contains("location", JournalStateApplier.SubscribedEvents); // case-insensitive
        Assert.DoesNotContain("Music", JournalStateApplier.SubscribedEvents);
    }
}
