using System.Text.Json.Nodes;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.MarketConnector.Eddn;
using ED.Assistant.Plugins.MarketConnector.Services;
using ED.Assistant.Plugins.MarketConnector.Settings;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>EDDN's replay queue: order, retries, the file kept while anything waits, docking.</summary>
public sealed class EddnOutboxTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 2, 30, TimeSpan.Zero);

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("ed-assistant-eddn-");
    private readonly ManualTime _time = new(Now);
    private readonly MemorySettings<EddnSettings> _settings = new(new EddnSettings());

    public void Dispose() => _folder.Delete(recursive: true);

    private string QueueFile => Path.Combine(_folder.FullName, EddnOutbox.FileName);

    private EddnOutbox Outbox(IEddnSender sender) =>
        new(sender, _settings, QueueFile, _time, TimeSpan.FromMinutes(1));

    private static JsonObject SystemMessage(int n) => new()
    {
        ["$schemaRef"] = EddnJournal.JournalSchema,
        ["message"] = new JsonObject { ["n"] = n }
    };

    private static JsonObject Station() => new()
    {
        ["$schemaRef"] = EddnMessages.CommoditySchema,
        ["message"] = new JsonObject()
    };

    private static int N(JsonObject message) => (int)message["message"]!["n"]!;

    [Fact]
    public async Task SendsInOrder_AndNeverTouchesTheDisk_WhenEddnIsUp()
    {
        var eddn = new RecordingEddn();
        using var outbox = Outbox(eddn);
        outbox.Enqueue(SystemMessage(1));
        outbox.Enqueue(SystemMessage(2));

        await outbox.FlushAsync(CancellationToken.None);

        Assert.Equal(new[] { 1, 2 }, eddn.Sent.Select(N).ToArray());
        Assert.Equal(0, outbox.Pending);
        Assert.False(File.Exists(QueueFile));
        Assert.StartsWith("Sent 2 messages to EDDN", outbox.LastResult);
    }

    [Fact]
    public async Task Outage_KeepsTheMessages_OnDisk_AndRetriesAMinuteLater()
    {
        var eddn = new ScriptedEddn(EddnResult.Failed);
        using var outbox = Outbox(eddn);
        outbox.Enqueue(SystemMessage(1));
        outbox.Enqueue(SystemMessage(2));

        await outbox.FlushAsync(CancellationToken.None);

        Assert.Equal(2, outbox.Pending);
        Assert.Single(eddn.Calls); // stops at the first failure
        Assert.True(File.Exists(QueueFile));
        Assert.StartsWith("EDDN couldn't be reached: 2 messages waiting", outbox.LastResult);

        // Not before the retry is due
        eddn.Result = EddnResult.Sent;
        await outbox.FlushAsync(CancellationToken.None);
        Assert.Single(eddn.Calls);

        _time.Now += TimeSpan.FromMinutes(1);
        await outbox.FlushAsync(CancellationToken.None);
        Assert.Equal(3, eddn.Calls.Count);
        Assert.Equal(0, outbox.Pending);
        Assert.False(File.Exists(QueueFile)); // removed once everything went
    }

    [Fact]
    public async Task WaitingMessages_SurviveARestart()
    {
        using (var before = Outbox(new ScriptedEddn(EddnResult.Failed)))
        {
            before.Enqueue(SystemMessage(7));
            before.Enqueue(SystemMessage(8));
            await before.FlushAsync(CancellationToken.None);
        }

        var eddn = new RecordingEddn();
        using var after = Outbox(eddn);
        Assert.Equal(2, after.Pending);

        await after.FlushAsync(CancellationToken.None);
        Assert.Equal(new[] { 7, 8 }, eddn.Sent.Select(N).ToArray());
    }

    [Fact]
    public async Task Refused_IsDropped_NotRetried()
    {
        var eddn = new ScriptedEddn(EddnResult.Rejected);
        using var outbox = Outbox(eddn);
        outbox.Enqueue(SystemMessage(1));

        await outbox.FlushAsync(CancellationToken.None);

        Assert.Equal(0, outbox.Pending);
        Assert.Contains("EDDN refused 1 message", outbox.LastResult);
    }

    [Fact]
    public async Task DelayUntilDocked_HoldsSystemData_UntilDocking()
    {
        await _settings.SaveAsync(new EddnSettings { DelayUntilDocked = true });
        var eddn = new RecordingEddn();
        using var outbox = Outbox(eddn);
        outbox.Enqueue(SystemMessage(1));
        outbox.Enqueue(SystemMessage(2));

        await outbox.FlushAsync(CancellationToken.None);
        Assert.Empty(eddn.Sent);
        Assert.Equal("2 messages waiting until you dock.", outbox.LastResult);
        Assert.True(File.Exists(QueueFile)); // kept in case the game or app closes first

        outbox.SetDocked(true);
        await outbox.FlushAsync(CancellationToken.None);
        Assert.Equal(2, eddn.Sent.Count);
    }

    [Fact]
    public async Task StationData_IsNeverHeldUntilDocked()
    {
        await _settings.SaveAsync(new EddnSettings { DelayUntilDocked = true });
        var eddn = new RecordingEddn();
        using var outbox = Outbox(eddn);
        outbox.Enqueue(Station());

        await outbox.FlushAsync(CancellationToken.None);

        Assert.Single(eddn.Sent);
    }

    [Fact]
    public async Task SwitchedOffData_IsDropped()
    {
        var eddn = new RecordingEddn();
        using var outbox = Outbox(eddn);
        outbox.Enqueue(SystemMessage(1));
        outbox.Enqueue(Station());
        await _settings.SaveAsync(new EddnSettings { SendSystemData = false });

        await outbox.FlushAsync(CancellationToken.None);

        var sent = Assert.Single(eddn.Sent);
        Assert.True(EddnOutbox.IsStation(sent));
        Assert.Equal(0, outbox.Pending);
    }

    [Fact]
    public void Queue_IsCapped_OldestDropped()
    {
        using var outbox = Outbox(new RecordingEddn());
        for (var i = 0; i < EddnOutbox.MaxPending + 5; i++)
            outbox.Enqueue(SystemMessage(i));

        Assert.Equal(EddnOutbox.MaxPending, outbox.Pending);
    }

    [Fact]
    public async Task UnreadableFile_IsIgnored()
    {
        await File.WriteAllTextAsync(QueueFile, "not json");

        using var outbox = Outbox(new RecordingEddn());

        Assert.Equal(0, outbox.Pending);
    }

    [Fact]
    public void Settings_ShowWhatWaits()
    {
        Assert.Null(EddnSettingsViewModel.WaitingText(0));
        Assert.Equal("1 message waiting to be sent", EddnSettingsViewModel.WaitingText(1));
        Assert.Equal("3 messages waiting to be sent", EddnSettingsViewModel.WaitingText(3));
    }

    [Fact]
    public async Task SystemData_FromLiveJournalLines_GoesToTheOutbox()
    {
        var host = new FakeJournalHost();
        var outbox = new RecordingOutbox();
        using var service = new SystemDataService(host, _settings, outbox, _time);

        host.Lines(EddnJournalTests.Fileheader, EddnJournalTests.LoadGame, EddnJournalTests.FsdJump, EddnJournalTests.Scan);

        // The jump (12:01) and scan (12:02) are within five minutes of 12:02:30
        Assert.Equal(2, outbox.Messages.Count);
        Assert.False(outbox.Docked);
        Assert.Equal(1, host.LineListeners);
        service.Dispose();
        Assert.Equal(0, host.LineListeners);
    }

    [Fact]
    public void SystemData_OldLines_AreNotSent()
    {
        _time.Now = Now + TimeSpan.FromHours(1);
        var host = new FakeJournalHost();
        var outbox = new RecordingOutbox();
        using var service = new SystemDataService(host, _settings, outbox, _time);

        host.Lines(EddnJournalTests.Fileheader, EddnJournalTests.LoadGame, EddnJournalTests.FsdJump, EddnJournalTests.Scan);

        Assert.Empty(outbox.Messages);
    }

    [Fact]
    public async Task SystemData_SwitchedOff_SendsNothing()
    {
        await _settings.SaveAsync(new EddnSettings { SendSystemData = false });
        var host = new FakeJournalHost();
        var outbox = new RecordingOutbox();
        using var service = new SystemDataService(host, _settings, outbox, _time);

        host.Lines(EddnJournalTests.Fileheader, EddnJournalTests.LoadGame, EddnJournalTests.FsdJump, EddnJournalTests.Scan);

        Assert.Empty(outbox.Messages);
    }

    private sealed class ScriptedEddn(EddnResult result) : IEddnSender
    {
        public EddnResult Result { get; set; } = result;
        public List<JsonObject> Calls { get; } = [];

        public Task<EddnResult> SendAsync(JsonObject message, CancellationToken cancellationToken = default)
        {
            Calls.Add(message);
            return Task.FromResult(Result);
        }
    }
}

internal sealed class RecordingOutbox : IEddnOutbox
{
    public List<JsonObject> Messages { get; } = [];
    public bool Docked { get; private set; }

    public void Enqueue(JsonObject message) => Messages.Add(message);
    public void SetDocked(bool docked) => Docked = docked;
}
