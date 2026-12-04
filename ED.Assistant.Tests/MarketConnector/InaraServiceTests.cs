using ED.Assistant.Plugins.MarketConnector.Edsm;
using ED.Assistant.Plugins.MarketConnector.Inara;
using ED.Assistant.Plugins.MarketConnector.Settings;
using static ED.Assistant.Tests.MarketConnector.InaraJournalTests;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>EDMC's Inara plugin: live events of the commander playing, uploaded together and not too often.</summary>
public sealed class InaraServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 14, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan FlushDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(2);

    private sealed class FakeInara : IInaraApi
    {
        public List<InaraUpload> Uploads { get; } = [];
        public Queue<EdsmReply> Replies { get; } = new();

        public Task<EdsmReply> SendAsync(InaraUpload upload, CancellationToken cancellationToken = default)
        {
            lock (Uploads)
                Uploads.Add(upload);
            return Task.FromResult(Replies.Count > 0 ? Replies.Dequeue() : new EdsmReply(EdsmOutcome.Sent, 200, "OK"));
        }

        public string[] Events()
        {
            lock (Uploads)
                return [.. Uploads.Select(u => string.Join(",", u.Events.Select(e => e.Name)))];
        }
    }

    private readonly FakeJournalHost _host = new();
    private readonly ManualTime _time = new(Now);
    private readonly FakeInara _inara = new();
    private readonly MemorySettings<InaraSettings> _settings = new(new InaraSettings { Enabled = true, ApiKey = "key" });
    private readonly InaraService _service;

    public InaraServiceTests()
    {
        _service = new InaraService(_host, _settings, _inara, _time, FlushDelay, MinInterval, RetryDelay);
    }

    public void Dispose() => _service.Dispose();

    private Task Flush() => _service.FlushAsync(CancellationToken.None);

    [Fact]
    public async Task Jump_UploadsWhatWaited()
    {
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();

        Assert.Equal(new[] { "setCommanderCredits,setCommanderShip,addCommanderTravelFSDJump" }, _inara.Events());
        var upload = _inara.Uploads.Single();
        Assert.Equal(("Jameson", "key"), (upload.Commander, upload.ApiKey));
        Assert.StartsWith("Sent 3 events to Inara", _service.LastResult);
    }

    [Fact]
    public async Task OtherEvents_WaitForAPause()
    {
        _host.Lines(Fileheader(), LoadGame());
        await Flush();
        Assert.Empty(_inara.Uploads);

        _time.Now += FlushDelay;
        await Flush();
        Assert.Single(_inara.Uploads);
    }

    [Fact]
    public async Task Uploads_AreSpacedOut()
    {
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();

        _host.Lines(Docked());
        await Flush();
        Assert.Single(_inara.Uploads);   // urgent, but Inara was called a moment ago

        _time.Now += MinInterval;
        await Flush();
        Assert.Equal("addCommanderTravelDock", _inara.Events()[1]);
    }

    [Fact]
    public void OldLines_AreNotSent()
    {
        _time.Now = Now + TimeSpan.FromHours(1);
        _host.Lines(Fileheader(), LoadGame(), FsdJump());

        Assert.Equal(0, _service.PendingCount);
    }

    [Fact]
    public async Task Disabled_SendsNothing()
    {
        await _settings.SaveAsync(new InaraSettings { Enabled = false, ApiKey = "key" });
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();

        Assert.Empty(_inara.Uploads);
        Assert.Equal(0, _service.PendingCount);
    }

    [Fact]
    public async Task RefusedKey_StopsUploads_UntilTheSettingsChange()
    {
        _inara.Replies.Enqueue(new EdsmReply(EdsmOutcome.Refused, 400, "Invalid API key"));
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();
        Assert.Contains("Invalid API key (400)", _service.LastResult);

        _host.Lines(Docked());
        _time.Now += MinInterval;
        await Flush();
        Assert.Single(_inara.Uploads);

        await _settings.SaveAsync(new InaraSettings { Enabled = true, ApiKey = "fixed" });
        _host.Lines(FsdJump("Alpha Centauri"));
        await Flush();
        Assert.Equal("fixed", _inara.Uploads[1].ApiKey);
    }

    [Fact]
    public async Task Unreachable_KeepsTheEvents_AndRetriesLater()
    {
        _inara.Replies.Enqueue(new EdsmReply(EdsmOutcome.Failed, 0, "offline"));
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();
        Assert.Equal(3, _service.PendingCount);

        _time.Now += MinInterval;
        await Flush();
        Assert.Single(_inara.Uploads);

        _time.Now += RetryDelay;
        await Flush();
        Assert.Equal(2, _inara.Uploads.Count);
        Assert.Equal(0, _service.PendingCount);
    }

    [Fact]
    public async Task EachCommander_IsItsOwnUpload()
    {
        _host.Lines(Fileheader(), LoadGame(), Fileheader(), LoadGame("Alt"), FsdJump());
        await Flush();
        _time.Now += MinInterval;
        await Flush();

        Assert.Equal(new[] { "Jameson", "Alt" }, _inara.Uploads.Select(u => u.Commander));
    }

    [Fact]
    public async Task SettingsTab_ShowsTheLastUpload()
    {
        _host.Lines(Fileheader(), LoadGame(), FsdJump());
        await Flush();

        var page = new InaraSettingsViewModel(_settings, _service);
        await page.LoadAsync(CancellationToken.None);

        Assert.StartsWith("Sent 3 events to Inara", page.LastResult);
        Assert.Null(page.Validate());
        page.ApiKey = " ";
        Assert.Equal("Inara API key is required", page.Validate());
    }
}
