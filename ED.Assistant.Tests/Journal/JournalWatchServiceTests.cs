using System.Text;
using System.Threading.Channels;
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

    [Fact]
    public void UnreadLength_IsNull_WhenEverythingWasRead()
    {
        var path = Write("Journal.a.log", "{\"event\":\"A\"}\n");

        Assert.Null(JournalWatchService.UnreadLength(new JournalTail(path, new FileInfo(path).Length)));
    }

    [Fact]
    public void UnreadLength_IsTheFileLength_WhenItGrewOrWasTruncated()
    {
        var path = Write("Journal.a.log", "{\"event\":\"A\"}\n");
        var length = new FileInfo(path).Length;

        Assert.Equal(length, JournalWatchService.UnreadLength(new JournalTail(path, 0)));
        // Shorter than read: the reader starts the file over, so it must be woken
        Assert.Equal(length, JournalWatchService.UnreadLength(new JournalTail(path, length + 100)));
    }

    [Fact]
    public void UnreadLength_IsNull_ForAMissingJournal()
    {
        var tail = new JournalTail(Path.Combine(_folder.FullName, "Journal.gone.log"), 0);

        Assert.Null(JournalWatchService.UnreadLength(tail));
    }

    [Fact]
    public async Task Poll_WakesTheReader_WhenTheJournalGrewWithoutANotification()
    {
        // The game keeps its journal open; Windows may never report these writes
        var path = Write("Journal.a.log", "{\"event\":\"A\"}\n");
        var tail = new JournalTail(path, new FileInfo(path).Length);
        var changes = Channel.CreateBounded<bool>(1);
        using var cts = new CancellationTokenSource();
        var poll = JournalWatchService.PollAsync(() => tail, changes.Writer, TimeSpan.FromMilliseconds(10), cts.Token);

        File.AppendAllText(path, "{\"event\":\"MultiSellExplorationData\"}\n");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.True(await changes.Reader.WaitToReadAsync(timeout.Token));
        await cts.CancelAsync();
        await poll;
    }

    [Fact]
    public async Task Poll_StaysQuiet_WhenNothingNewWasWritten()
    {
        var path = Write("Journal.a.log", "{\"event\":\"A\"}\n");
        var tail = new JournalTail(path, new FileInfo(path).Length);
        var changes = Channel.CreateBounded<bool>(1);
        using var cts = new CancellationTokenSource();
        var poll = JournalWatchService.PollAsync(() => tail, changes.Writer, TimeSpan.FromMilliseconds(10), cts.Token);

        await Task.Delay(150);
        await cts.CancelAsync();
        await poll;

        Assert.False(changes.Reader.TryRead(out _));
    }

    [Fact]
    public async Task Poll_WakesTheReaderOnce_ForTheSameUnfinishedLine()
    {
        // A partial line leaves the read position where it was: it must not wake the reader every tick
        var path = Write("Journal.a.log", "{\"event\":\"A\"}\n{\"event\":\"B");
        var tail = new JournalTail(path, File.ReadAllText(path).IndexOf('\n') + 1);
        var changes = Channel.CreateBounded<bool>(1);
        using var cts = new CancellationTokenSource();
        var poll = JournalWatchService.PollAsync(() => tail, changes.Writer, TimeSpan.FromMilliseconds(10), cts.Token);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.True(await changes.Reader.WaitToReadAsync(timeout.Token));
        Assert.True(changes.Reader.TryRead(out _));

        await Task.Delay(150);
        Assert.False(changes.Reader.TryRead(out _));

        // The game finishes the line: new bytes, so the reader is woken again
        File.AppendAllText(path, "\"}\n");
        Assert.True(await changes.Reader.WaitToReadAsync(timeout.Token));

        await cts.CancelAsync();
        await poll;
    }

    [Fact]
    public async Task Poll_DoesNothing_WithoutAJournal()
    {
        var changes = Channel.CreateBounded<bool>(1);
        using var cts = new CancellationTokenSource();
        var poll = JournalWatchService.PollAsync(() => null, changes.Writer, TimeSpan.FromMilliseconds(10), cts.Token);

        await Task.Delay(100);
        await cts.CancelAsync();
        await poll;

        Assert.False(changes.Reader.TryRead(out _));
    }
}
