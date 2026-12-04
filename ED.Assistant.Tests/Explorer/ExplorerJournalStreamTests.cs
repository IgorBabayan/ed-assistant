using System.Text;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.Explorer.Data;
using ED.Assistant.Plugins.Explorer.Journal;
using ED.Assistant.Plugins.Explorer.Services;
using Microsoft.EntityFrameworkCore;

namespace ED.Assistant.Tests.Explorer;

/// <summary>Explorer follows the host's live journal batches instead of reading the files again.</summary>
public sealed class ExplorerJournalStreamTests : IDisposable
{
    private const string FirstFile = "Journal.2026-12-04T060000.01.log";
    private const string NextFile = "Journal.2026-12-04T090000.01.log";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-explorer-stream-");
    private readonly ExplorerDbFactory _factory;
    private readonly FakeHost _host;

    public ExplorerJournalStreamTests()
    {
        _factory = new ExplorerDbFactory(Path.Combine(_folder.FullName, "explorer.db"));
        _host = new FakeHost(_folder.FullName);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _folder.Delete(recursive: true);
    }

    private sealed class FakeHost(string folder) : IPluginHost
    {
        public event EventHandler? JournalChanged;
        public event EventHandler<PluginJournalBatch>? JournalLinesRead;

        public Task<string> GetJournalFolderAsync(CancellationToken cancellationToken = default) => Task.FromResult(folder);

        public void Changed() => JournalChanged?.Invoke(this, EventArgs.Empty);
        public void Lines(PluginJournalBatch batch) => JournalLinesRead?.Invoke(this, batch);
    }

    private static string ScanLine(int bodyId, string name) =>
        $$"""{"timestamp":"2026-12-04T06:0{{bodyId}}:00Z","event":"Scan","ScanType":"Detailed","BodyName":"{{name}}","BodyID":{{bodyId}},"StarSystem":"Sol","SystemAddress":10477373803,"PlanetClass":"Icy body","TerraformState":"","MassEM":0.1,"WasDiscovered":false,"WasMapped":false}""";

    private static PluginJournalBatch Batch(string file, long start, long end, params string[] lines) =>
        new(file, start, end, lines.Select(l => new PluginJournalEntry(l.Contains("\"Scan\"") ? "Scan" : "Music", l)).ToArray());

    // Appends lines to a journal file; returns the byte range they occupy
    private (long Start, long End) Append(string file, params string[] lines)
    {
        var path = Path.Combine(_folder.FullName, file);
        var start = File.Exists(path) ? new FileInfo(path).Length : 0;
        File.AppendAllText(path, string.Concat(lines.Select(l => l + "\r\n")), new UTF8Encoding(false));
        return (start, new FileInfo(path).Length);
    }

    private string[] BodyNames()
    {
        using var db = _factory.Create();
        return db.Bodies.AsNoTracking().OrderBy(b => b.BodyId).Select(b => b.BodyName).ToArray();
    }

    private (string? File, long Position) Cursor()
    {
        using var db = _factory.Create();
        var cursor = db.Cursors.AsNoTracking().Single();
        return (cursor.FileName, cursor.Position);
    }

    private async Task<(ExplorerSyncService Sync, List<ExplorerSyncResult> Results)> StartAsync()
    {
        var sync = new ExplorerSyncService(_factory, _host);
        var results = new List<ExplorerSyncResult>();
        sync.Synced += (_, r) => { lock (results) results.Add(r); };
        await sync.StartAsync(CancellationToken.None);
        return (sync, results);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the Explorer sync");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task LiveBatch_IsAppliedWithoutReadingTheFile()
    {
        Append(FirstFile, ScanLine(1, "Sol 1"));
        var (sync, results) = await StartAsync();
        using var disposeSync = sync;
        Assert.Equal(new[] { "Sol 1" }, BodyNames());

        // The batch carries a body the file doesn't have: only the stream can add it
        var (start, end) = Append(FirstFile, ScanLine(2, "Sol 2"));
        _host.Lines(Batch(FirstFile, start, end, ScanLine(3, "Only in the batch")));
        _host.Changed();   // the change for that batch: no file read

        // Synced comes after the save
        await WaitUntil(() => { lock (results) return results.Any(r => !r.IsInitialImport && r.BodiesAdded == 1); });
        Assert.Equal(new[] { "Sol 1", "Only in the batch" }, BodyNames());
        Assert.Equal((FirstFile, end), Cursor());
    }

    [Fact]
    public async Task Gap_FallsBackToTheFiles()
    {
        Append(FirstFile, ScanLine(1, "Sol 1"));
        var (sync, _) = await StartAsync();
        using var disposeSync = sync;

        // A batch was missed: the next one doesn't start at the cursor
        Append(FirstFile, ScanLine(2, "Sol 2"));
        var (start, end) = Append(FirstFile, ScanLine(3, "Sol 3"));
        _host.Lines(Batch(FirstFile, start, end, ScanLine(3, "Sol 3")));

        await WaitUntil(() => BodyNames().Length == 3);
        Assert.Equal(new[] { "Sol 1", "Sol 2", "Sol 3" }, BodyNames());
        Assert.Equal((FirstFile, end), Cursor());
    }

    [Fact]
    public async Task NewJournalFile_ReadsTheRestOfTheOldOneToo()
    {
        Append(FirstFile, ScanLine(1, "Sol 1"));
        var (sync, _) = await StartAsync();
        using var disposeSync = sync;

        Append(FirstFile, ScanLine(2, "Sol 2"));   // written before the game switched files
        var (start, end) = Append(NextFile, ScanLine(3, "Sol 3"));
        _host.Lines(Batch(NextFile, start, end, ScanLine(3, "Sol 3")));

        await WaitUntil(() => BodyNames().Length == 3);
        Assert.Equal((NextFile, end), Cursor());
    }

    [Fact]
    public async Task ManualReload_WithoutABatch_StillReadsTheFiles()
    {
        Append(FirstFile, ScanLine(1, "Sol 1"));
        var (sync, _) = await StartAsync();
        using var disposeSync = sync;

        Append(FirstFile, ScanLine(2, "Sol 2"));
        _host.Changed();

        await WaitUntil(() => BodyNames().Length == 2);
    }

    [Fact]
    public async Task BatchesAlreadyImported_AreSkipped()
    {
        var (start, end) = Append(FirstFile, ScanLine(1, "Sol 1"));
        var (sync, _) = await StartAsync();
        using var disposeSync = sync;

        _host.Lines(Batch(FirstFile, start, end, ScanLine(1, "Renamed if applied twice")));
        var (start2, end2) = Append(FirstFile, ScanLine(2, "Sol 2"));
        _host.Lines(Batch(FirstFile, start2, end2, ScanLine(2, "Sol 2")));

        await WaitUntil(() => Cursor().Position == end2);
        Assert.Equal(new[] { "Sol 1", "Sol 2" }, BodyNames());
    }

    [Theory]
    // Expected action by name: the enum is internal to the plugin
    [InlineData(null, 0L, FirstFile, 0L, 10L, "CatchUp")]          // nothing imported yet
    [InlineData(NextFile, 50L, FirstFile, 0L, 10L, "Skip")]        // an older file
    [InlineData(FirstFile, 50L, FirstFile, 0L, 50L, "Skip")]       // already read
    [InlineData(FirstFile, 50L, FirstFile, 50L, 90L, "Apply")]     // continues the cursor
    [InlineData(FirstFile, 50L, FirstFile, 60L, 90L, "CatchUp")]   // lines missed in between
    [InlineData(FirstFile, 50L, FirstFile, 40L, 90L, "CatchUp")]   // overlaps the cursor
    [InlineData(FirstFile, 50L, NextFile, 0L, 30L, "CatchUp")]     // a new file: the old one's end may be unread
    public void BatchPosition(string? cursorFile, long cursorPosition, string file, long start, long end, string expected)
        => Assert.Equal(expected,
            JournalBatchPosition.Decide(cursorFile, cursorPosition, new PluginJournalBatch(file, start, end, [])).ToString());

    [Fact]
    public void Processor_NamedEvents_SkipTheOthersWithoutParsing()
    {
        var processor = new ExplorerJournalProcessor([]);

        processor.Apply("Music", ScanLine(1, "Not a scan event"));
        processor.Apply("Scan", ScanLine(2, "Sol 2"));

        Assert.Equal(new[] { "Sol 2" }, processor.GetChanges().Added.Select(b => b.BodyName));
        Assert.True(ExplorerJournalProcessor.Handles("MultiSellExplorationData"));
        Assert.False(ExplorerJournalProcessor.Handles("Music"));
    }
}
