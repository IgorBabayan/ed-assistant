using System.Text;
using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Application.Storage;

namespace ED.Assistant.Tests.Journal;

/// <summary>Loading the journal files: large files read in blocks, the last line counts, the time is logged.</summary>
public sealed class LogStorageTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-logs-");

    public void Dispose() => _folder.Delete(recursive: true);

    private const string Rank =
        """{"timestamp":"2026-12-05T10:00:01Z","event":"Rank","Combat":3,"Trade":8,"Explore":13,"Soldier":0,"Exobiologist":9,"Empire":12,"Federation":2,"CQC":0}""";

    [Fact]
    public async Task LargeFile_WithAByteOrderMark_IsReadToTheEnd()
    {
        // Several read blocks of lines nobody listens to, then the one that matters
        var music = """{"timestamp":"2026-12-05T10:00:00Z","event":"Music","MusicTrack":"Exploration"}""";
        var text = new StringBuilder();
        while (text.Length < ApplierBlocks() * 3)
            text.Append(music).Append("\r\n");
        text.Append(Rank).Append("\r\n");
        var path = Path.Combine(_folder.FullName, "Journal.2026-12-05T100000.01.log");
        await File.WriteAllTextAsync(path, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var state = await new LogStorage(new JournalStateApplier()).LoadLastLogsAsync(_folder.FullName, days: 0);

        Assert.Equal(13, state.Ranks!.Explore);
        Assert.Equal("Journal.2026-12-05T100000.01.log", state.FileName);
    }

    [Fact]
    public async Task FolderWithoutJournals_SaysWhichFolderWasRead()
    {
        // e.g. the Proton prefix's "Saved Games" picked instead of the Elite Dangerous folder in it
        File.WriteAllText(Path.Combine(_folder.FullName, "Status.json"), "{}");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new LogStorage(new JournalStateApplier()).LoadLastLogsAsync(_folder.FullName, days: 0));

        Assert.Equal($"No journal files (Journal.*.log) in '{_folder.FullName}'.", error.Message);
    }

    [Fact]
    public async Task SeveralFiles_AreReadInOrder()
    {
        await File.WriteAllTextAsync(Path.Combine(_folder.FullName, "Journal.2026-12-04T100000.01.log"),
            Rank.Replace("\"Combat\":3", "\"Combat\":2") + "\n");
        await File.WriteAllTextAsync(Path.Combine(_folder.FullName, "Journal.2026-12-05T100000.01.log"), Rank + "\n");

        var state = await new LogStorage(new JournalStateApplier()).LoadLastLogsAsync(_folder.FullName, days: 0);

        Assert.Equal(3, state.Ranks!.Combat);
        Assert.Equal("Journal.2026-12-05T100000.01.log (+1 earlier files)", state.FileName);
    }

    [Theory]
    [InlineData(1, 0, 512 * 1024, 42.0, "Journal: read 1 file (0.5 MB) in 42 ms")]
    [InlineData(12, 10, 40265318, 1240.4, "Journal: read 12 files (10 from the cache, 38.4 MB) in 1,240 ms")]
    public void LoadReport_SaysHowLongTheLoadTook(int files, int cached, long bytes, double ms, string report) =>
        Assert.Equal(report, LogStorage.LoadReport(files, cached, bytes, TimeSpan.FromMilliseconds(ms)));

    // The journal cache

    private const string Music = """{"timestamp":"2026-12-05T10:00:00Z","event":"Music","MusicTrack":"Exploration"}""";

    private string CachePath => Path.Combine(_folder.FullName, "cache", JournalLineCache.FileName);

    private LogStorage Cached(int pageLines = 1) =>
        new(new JournalStateApplier(), new JournalLineCache(CachePath, JournalStateApplier.SubscribedEvents), pageLines);

    private string Journal(string day, params string[] lines)
    {
        var path = Path.Combine(_folder.FullName, $"Journal.2026-12-{day}T100000.01.log");
        File.WriteAllText(path, string.Join("\n", lines) + "\n");
        return path;
    }

    [Fact]
    public async Task Cache_SecondLoad_ReplaysUnchangedOlderFiles()
    {
        var old = Journal("01", Music, Rank.Replace("\"Combat\":3", "\"Combat\":1"), Music);
        Journal("02", Music, Music);
        var storage = Cached();
        var first = await LoadAsync(storage);
        Assert.Equal(1, first.Ranks!.Combat);
        Assert.True(File.Exists(CachePath));

        var cache = new JournalLineCache(CachePath, JournalStateApplier.SubscribedEvents);
        var entry = cache.Load()[Path.GetFileName(old)];
        Assert.Equal(3, entry.LineCount);
        Assert.Single(entry.Lines); // the Music lines aren't kept

        // Proof the second load replays the cache: its copy of the old file says Combat 7
        var saved = cache.Load();
        saved[entry.Name] = entry with { Lines = [Rank.Replace("\"Combat\":3", "\"Combat\":7")] };
        cache.Save(saved.Values);
        var second = await LoadAsync(storage);

        Assert.Equal(7, second.Ranks!.Combat);
    }

    [Fact]
    public async Task Cache_IsNotRewritten_WhenNothingChanged()
    {
        Journal("01", Rank);
        Journal("02", Music);
        var storage = Cached();
        await LoadAsync(storage);
        var written = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(CachePath, written);

        await LoadAsync(storage);

        Assert.Equal(written, File.GetLastWriteTimeUtc(CachePath));
    }

    [Fact]
    public async Task Cache_DropsFilesThatLeftTheWindow()
    {
        var cache = new JournalLineCache(CachePath, JournalStateApplier.SubscribedEvents);
        cache.Save([new JournalLineCache.Entry("Journal.2020-01-01T100000.01.log", 1, 1, 1, [])]);
        Journal("01", Rank);

        await LoadAsync(Cached());

        var names = cache.Load().Keys;
        Assert.DoesNotContain("Journal.2020-01-01T100000.01.log", names);
        Assert.Contains("Journal.2026-12-01T100000.01.log", names);
    }

    [Fact]
    public async Task Cache_ChangedFile_IsReadAgain()
    {
        var old = Journal("01", Rank.Replace("\"Combat\":3", "\"Combat\":1"));
        Journal("02", Music);
        var storage = Cached();
        await LoadAsync(storage);

        // The older journal changes (a copy restored, a file edited): its new lines count
        File.WriteAllText(old, Rank.Replace("\"Combat\":3", "\"Combat\":5") + "\n" + Music + "\n");
        var state = await LoadAsync(storage);

        Assert.Equal(5, state.Ranks!.Combat);
    }

    [Fact]
    public void Plan_NewestFilesFillingTheJournalPage_AreReadInFull()
    {
        var a = Journal("01", Music, Music);
        var b = Journal("02", Music, Music);
        var c = Journal("03", Music, Music);
        var cached = new[] { a, b, c }.Select(p => new FileInfo(p)).ToDictionary(
            info => info.Name,
            info => new JournalLineCache.Entry(info.Name, info.Length, info.LastWriteTimeUtc.Ticks, 2, []));

        var plan = LogStorage.Plan([a, b, c], cached, logCapacity: 3);

        // c (2 lines) and b (4 in all) fill 3 lines: only a comes from the cache
        Assert.Equal(new[] { true, false, false }, plan.Select(p => p.UseCache).ToArray());
    }

    [Fact]
    public void Plan_UnknownOrChangedFiles_AreRead()
    {
        var a = Journal("01", Music);
        var b = Journal("02", Music);
        var cached = new Dictionary<string, JournalLineCache.Entry>
        {
            [Path.GetFileName(a)] = new(Path.GetFileName(a), 1, 0, 1, []) // size and time differ
        };

        var plan = LogStorage.Plan([a, b], cached, logCapacity: 0);

        Assert.All(plan, p => Assert.False(p.UseCache));
    }

    [Fact]
    public async Task FullRead_NeverUsesTheCache()
    {
        Journal("01", Rank);

        await Cached().LoadLastLogsAsync(_folder.FullName, days: 0);

        Assert.False(File.Exists(CachePath));
    }

    /// <summary>A load of these test journals (dated 2026) with a window wide enough for all of them.</summary>
    private async Task<JournalState> LoadAsync(LogStorage storage)
    {
        var days = (int)(DateTime.Now - new DateTime(2026, 11, 1)).TotalDays + 1;
        return await storage.LoadLastLogsAsync(_folder.FullName, Math.Max(days, 1));
    }

    private static int ApplierBlocks() => JournalStateApplier.ReadBufferSize;
}
