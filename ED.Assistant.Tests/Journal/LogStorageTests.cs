using System.Text;
using ED.Assistant.Application.State;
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
    [InlineData(1, 512 * 1024, 42.0, "Journal: read 1 file (0.5 MB) in 42 ms")]
    [InlineData(12, 40265318, 1240.4, "Journal: read 12 files (38.4 MB) in 1,240 ms")]
    public void LoadReport_SaysHowLongTheLoadTook(int files, long bytes, double ms, string report) =>
        Assert.Equal(report, LogStorage.LoadReport(files, bytes, TimeSpan.FromMilliseconds(ms)));

    private static int ApplierBlocks() => JournalStateApplier.ReadBufferSize;
}
