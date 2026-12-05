using System.Text;
using ED.Assistant.Application.JournalLoading;

namespace ED.Assistant.Tests.Journal;

/// <summary>Reading what the game appended to the journal being written.</summary>
public sealed class JournalWatchServiceTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-watch-");

    public void Dispose() => _folder.Delete(recursive: true);

    private string Write(string name, string text, bool bom = false)
    {
        var path = Path.Combine(_folder.FullName, name);
        File.WriteAllText(path, text, new UTF8Encoding(bom));
        return path;
    }

    [Fact]
    public async Task CompleteLines_AreRead_TheUnfinishedOneWaits()
    {
        var path = Write("Journal.a.log", "{\"event\":\"A\"}\r\n\r\n{\"event\":\"B\"}\n{\"event\":\"C");

        var (lines, position) = await JournalWatchService.ReadCompleteLinesAsync(path, 0);

        Assert.Equal(new[] { "{\"event\":\"A\"}", "{\"event\":\"B\"}" }, lines);
        Assert.Equal(File.ReadAllText(path).LastIndexOf('\n') + 1, position);

        File.AppendAllText(path, "\"}\n");
        (lines, position) = await JournalWatchService.ReadCompleteLinesAsync(path, position);

        Assert.Equal(new[] { "{\"event\":\"C\"}" }, lines);
        Assert.Equal(new FileInfo(path).Length, position);
    }

    [Fact]
    public async Task ByteOrderMark_IsDropped_FromTheFirstLine()
    {
        var path = Write("Journal.a.log", "{\"event\":\"A\"}\n", bom: true);

        var (lines, _) = await JournalWatchService.ReadCompleteLinesAsync(path, 0);

        Assert.Equal("{\"event\":\"A\"}", Assert.Single(lines));
    }

    [Fact]
    public async Task LinesAcrossReadBlocks_AreWhole()
    {
        // Lines longer than a read block, and non-ASCII text split between blocks
        var longLine = "{\"event\":\"Long\",\"Text\":\"" + new string('é', 50_000) + "\"}";
        var path = Write("Journal.a.log", $"{longLine}\n{longLine}\n");

        var (lines, position) = await JournalWatchService.ReadCompleteLinesAsync(path, 0);

        Assert.Equal(new[] { longLine, longLine }, lines);
        Assert.Equal(new FileInfo(path).Length, position);
    }

    [Fact]
    public async Task TruncatedFile_IsReadFromTheStart()
    {
        var path = Write("Journal.a.log", "{\"event\":\"A\"}\n");

        var (lines, _) = await JournalWatchService.ReadCompleteLinesAsync(path, 10_000);

        Assert.Single(lines);
    }

    [Fact]
    public void ListFrom_SkipsJournalsBeforeTheCurrentOne()
    {
        var old = Write("Journal.2026-12-01T100000.01.log", "");
        var current = Write("Journal.2026-12-02T100000.01.log", "");
        var next = Write("Journal.2026-12-03T100000.01.log", "");
        Write("Status.json", "{}");

        Assert.Equal(new[] { current, next }, JournalWatchService.ListFrom(_folder.FullName, current));
        Assert.Equal(new[] { old, current, next }, JournalWatchService.ListFrom(_folder.FullName, null));
    }
}
