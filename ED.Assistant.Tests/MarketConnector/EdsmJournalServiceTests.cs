using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Edsm;
using ED.Assistant.Plugins.MarketConnector.Settings;
using static ED.Assistant.Tests.MarketConnector.EdsmJournalTests;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>EDMC's EDSM plugin: the live flight log of the set-up commander, uploaded in batches.</summary>
public sealed class EdsmJournalServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan FlushDelay = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(1);

    private sealed class FakeEdsm : IEdsmApi
    {
        public List<EdsmUpload> Uploads { get; } = [];
        public Queue<EdsmReply> Replies { get; } = new();
        public IReadOnlySet<string>? Discarded { get; set; }
        public int DiscardReads { get; private set; }

        public Task<IReadOnlySet<string>?> GetDiscardedAsync(CancellationToken cancellationToken = default)
        {
            DiscardReads++;
            return Task.FromResult(Discarded);
        }

        public Task<EdsmReply> SendAsync(EdsmUpload upload, CancellationToken cancellationToken = default)
        {
            lock (Uploads)
                Uploads.Add(upload);
            return Task.FromResult(Replies.Count > 0 ? Replies.Dequeue() : new EdsmReply(EdsmOutcome.Sent, 100, "OK"));
        }

        /// <summary>Each upload's events: "LoadGame,FSDJump".</summary>
        public string[] Events()
        {
            lock (Uploads)
                return [.. Uploads.Select(u => string.Join(",", u.Events.Select(e => (string)e["event"]!)))];
        }
    }

    private readonly FakeJournalHost _host = new();
    private readonly ManualTime _time = new(Now);
    private readonly FakeEdsm _edsm = new();
    private readonly MemorySettings<EdsmSettings> _settings =
        new(new EdsmSettings { Enabled = true, CommanderName = "Jameson", ApiKey = "key" });
    private readonly EdsmJournalService _service;

    public EdsmJournalServiceTests()
    {
        _service = new EdsmJournalService(_host, _settings, _edsm, _time, FlushDelay, RetryDelay);
    }

    public void Dispose() => _service.Dispose();

    private Task Flush() => _service.FlushAsync(CancellationToken.None);

    [Fact]
    public async Task Jump_UploadsWhatWaited_InOneBatch()
    {
        _host.Lines(Fileheader(), LoadGame(), Event("MarketBuy"), FsdJump());
        await Flush();

        Assert.Equal(new[] { "LoadGame,MarketBuy,FSDJump" }, _edsm.Events());
        var upload = _edsm.Uploads.Single();
        Assert.Equal(("Jameson", "key", "4.2.0.100", "r1 "), (upload.Commander, upload.ApiKey, upload.GameVersion, upload.GameBuild));
        Assert.Equal("Sol", (string?)upload.Events[2]["_systemName"]);
        Assert.Equal(0, _service.PendingCount);
        Assert.StartsWith("Sent 3 events to EDSM", _service.LastResult);
    }

    [Fact]
    public async Task OtherEvents_WaitForAPause()
    {
        _host.Lines(Fileheader(), LoadGame(), Event("MarketBuy"));
        await Flush();
        Assert.Empty(_edsm.Uploads);
        Assert.Equal(2, _service.PendingCount);

        _time.Now += FlushDelay;
        await Flush();
        Assert.Equal(new[] { "LoadGame,MarketBuy" }, _edsm.Events());
    }

    [Fact]
    public async Task OldLines_AreTheJournalCatchingUp_NotSent()
    {
        _time.Now = Now + TimeSpan.FromHours(1);
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();

        Assert.Equal(0, _service.PendingCount);
        Assert.Empty(_edsm.Uploads);
    }

    [Fact]
    public async Task Disabled_SendsNothing_ButStillFollowsTheGame()
    {
        await _settings.SaveAsync(new EdsmSettings { Enabled = false, CommanderName = "Jameson", ApiKey = "key" });
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();
        Assert.Empty(_edsm.Uploads);

        await _settings.SaveAsync(new EdsmSettings { Enabled = true, CommanderName = "Jameson", ApiKey = "key" });
        _host.Lines(Docked());
        await Flush();

        var docked = Assert.Single(_edsm.Uploads).Events.Single();
        Assert.Equal("Sol", (string?)docked["_systemName"]);   // the jump made while disabled
    }

    [Fact]
    public async Task AnotherCommander_IsNotSent()
    {
        _host.Lines(Fileheader(), LoadGame("Someone Else"), FsdJump());
        await Flush();

        Assert.Empty(_edsm.Uploads);
        Assert.Contains("CMDR Someone Else", _service.LastResult);
    }

    [Fact]
    public async Task CommanderName_MatchesWhateverTheCase()
    {
        await _settings.SaveAsync(new EdsmSettings { Enabled = true, CommanderName = " jameson ", ApiKey = "key" });
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();

        Assert.Equal("jameson", _edsm.Uploads.Single().Commander);
    }

    [Fact]
    public async Task RefusedKey_StopsUploads_UntilTheSettingsChange()
    {
        _edsm.Replies.Enqueue(new EdsmReply(EdsmOutcome.Refused, 203, "Commander name/API Key not found"));
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();
        Assert.Contains("Commander name/API Key not found (203)", _service.LastResult);

        _host.Lines(Docked());
        await Flush();
        Assert.Single(_edsm.Uploads);
        Assert.Equal(0, _service.PendingCount);

        await _settings.SaveAsync(new EdsmSettings { Enabled = true, CommanderName = "Jameson", ApiKey = "fixed" });
        _host.Lines(FsdJump("Alpha Centauri"));
        await Flush();
        Assert.Equal(2, _edsm.Uploads.Count);
        Assert.Equal("fixed", _edsm.Uploads[1].ApiKey);
    }

    [Fact]
    public async Task Unreachable_KeepsTheEvents_AndRetriesLater()
    {
        _edsm.Replies.Enqueue(new EdsmReply(EdsmOutcome.Failed, 0, "No route to host"));
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();
        Assert.Equal(2, _service.PendingCount);
        Assert.Contains("will be sent later", _service.LastResult);

        _host.Lines(Docked());   // urgent, but EDSM is down: wait for the retry
        await Flush();
        Assert.Single(_edsm.Uploads);

        _time.Now += RetryDelay;
        await Flush();
        Assert.Equal("LoadGame,FSDJump,Docked", _edsm.Events()[1]);
        Assert.Equal(0, _service.PendingCount);
    }

    [Fact]
    public async Task Rejected_IsDropped()
    {
        _edsm.Replies.Enqueue(new EdsmReply(EdsmOutcome.Rejected, 302, "Message could not be decoded"));
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();

        Assert.Equal(0, _service.PendingCount);
        Assert.Contains("didn't accept 2 events", _service.LastResult);
    }

    [Fact]
    public async Task EdsmsDiscardList_IsReadOnceBeforeUploading()
    {
        _edsm.Discarded = new HashSet<string> { "MarketBuy" };
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();
        _host.Lines(Event("MarketBuy"), Docked());
        await Flush();

        Assert.Equal(1, _edsm.DiscardReads);
        Assert.Equal("Docked", _edsm.Events()[1]);
    }

    [Fact]
    public async Task EachGameSession_IsItsOwnUpload()
    {
        _host.Lines(Fileheader(), LoadGame(), Event("MarketBuy"),
            Fileheader("4.2.1.0"), $$"""{"timestamp":"2026-12-04T14:00:00Z","event":"LoadGame","Commander":"Jameson","gameversion":"4.2.1.0","build":"r2 "}""",
            FsdJump());
        await Flush();

        Assert.Equal(new[] { "LoadGame,MarketBuy", "LoadGame,FSDJump" }, _edsm.Events());
        Assert.Equal("4.2.1.0", _edsm.Uploads[1].GameVersion);
    }

    [Fact]
    public async Task BackgroundLoop_UploadsOnAJump()
    {
        using var stop = new CancellationTokenSource();
        var run = _service.StartAsync(stop.Token);

        _host.Lines(Fileheader(), LoadGame(), FsdJump());

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_edsm.Events().Length == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting for the upload");
            await Task.Delay(20);
        }

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.Equal("LoadGame,FSDJump", _edsm.Events()[0]);
    }

    [Fact]
    public async Task SettingsTab_ShowsTheLastUpload()
    {
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();

        var page = new EdsmSettingsViewModel(_settings, _service);
        await page.LoadAsync(CancellationToken.None);

        Assert.StartsWith("Sent 2 events to EDSM", page.LastResult);
        Assert.True(page.Enabled);
        Assert.Null(page.Validate());
    }
}
