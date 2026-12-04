using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Status;
using ED.Assistant.Domain.Config;
using ED.Assistant.Domain.Status;
using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;
using Genus = ED.Assistant.Data.Biology.Genus;

namespace ED.Assistant.Tests.Exobiology;

/// <summary>Samples are pinned to the Status.json position; the distance to them decides the next sample.</summary>
public sealed class SampleDistanceTrackerTests
{
    private const string Tectonicas = "$Codex_Ent_Stratum_07_Name;";
    private const string Bacterium = "$Codex_Ent_Bacterial_01_Name;";
    private const string Body = "Byeia Aod ZB-F c11-8 2 a";
    private const double Radius = 1_000_000;
    private static readonly double MetresPerDegree = Radius * Math.PI / 180;

    private sealed class FakeStatus : IStatusWatchService
    {
        public GameStatus? Current { get; private set; }
        public event EventHandler<GameStatus>? StatusChanged;
        public int Subscribers => StatusChanged?.GetInvocationList().Length ?? 0;

        public void Publish(GameStatus status)
        {
            Current = status;
            StatusChanged?.Invoke(this, status);
        }

        public Task StartAsync(string journalFolder, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class Catalog : IGenusCatalog
    {
        public int Reads { get; private set; }

        public Task<IReadOnlyList<Genus>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Genus>>([]);

        public Task<IReadOnlyDictionary<string, Genus>> GetByCodexNameAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult<IReadOnlyDictionary<string, Genus>>(new Dictionary<string, Genus>(StringComparer.OrdinalIgnoreCase)
            {
                [Tectonicas] = new() { Id = 2508, Name = "Stratum Tectonicas", Value = 19_010_800, CodexType = "s", CodexName = Tectonicas, Distance = 500 },
                [Bacterium] = new() { Id = 1201, Name = "Bacterium Aurasus", Value = 1_000_000, CodexType = "b", CodexName = Bacterium, Distance = 500 }
            });
        }
    }

    private sealed class RecordingSpeech : ISpeechService
    {
        public List<string> Said { get; } = [];
        public bool IsEnabled => true;
        public void Say(string text, SpeechPriority priority = SpeechPriority.Normal) => Said.Add(text);
        public void StopAll() { }
    }

    private readonly FakeStatus _status = new();
    private readonly Catalog _catalog = new();
    private readonly RecordingSpeech _speech = new();
    private readonly List<SampleProgress?> _published = [];

    private SampleDistanceTracker Create()
    {
        var tracker = new SampleDistanceTracker(_status, _catalog, new VoiceAnnouncer(_speech, () => new VoiceSettings()));
        tracker.ProgressChanged += (_, p) => _published.Add(p);
        return tracker;
    }

    /// <summary>On foot on <see cref="Body"/>, <paramref name="northMetres"/> north of 0°/0°.</summary>
    private static GameStatus At(double northMetres, string? body = Body) =>
        new(DateTimeOffset.UtcNow, GameStatus.HasLatLongFlag, GameStatus.OnFootFlag,
            northMetres / MetresPerDegree, 0, Radius, body);

    private static SampleAlert Sample(int samples, string speciesId = Tectonicas, string species = "Stratum Tectonicas", int bodyId = 5) =>
        new(1, bodyId, species, samples, speciesId, Body);

    [Fact]
    public void SurfaceDistance_IsTheGreatCircleDistance()
    {
        Assert.Equal(0, SampleDistanceTracker.SurfaceDistance(10, 20, 10, 20, Radius), 6);
        Assert.Equal(Math.PI * Radius / 2, SampleDistanceTracker.SurfaceDistance(0, 0, 0, 90, Radius), 3);
        Assert.Equal(Math.PI * Radius, SampleDistanceTracker.SurfaceDistance(90, 0, -90, 0, Radius), 3);
        Assert.Equal(250, SampleDistanceTracker.SurfaceDistance(0, 0, 250 / MetresPerDegree, 0, Radius), 6);
    }

    [Fact]
    public async Task FirstSample_PinsThePosition_AndUsesTheColonyRange()
    {
        using var tracker = Create();
        _status.Publish(At(0));

        await tracker.OnSamplesAsync([Sample(1)]);

        var progress = Assert.IsType<SampleProgress>(tracker.Current);
        Assert.Equal("Stratum Tectonicas", progress.Species);
        Assert.Equal(Body, progress.BodyName);
        Assert.Equal(1, progress.Samples);
        Assert.Equal(500, progress.ColonyRange);
        Assert.Equal(0, progress.NearestDistance!.Value, 6);
        Assert.False(progress.IsClear);
        Assert.Same(progress, Assert.Single(_published));
    }

    [Fact]
    public async Task WalkingAway_PublishesWholeMetres_AndSaysClearOnce()
    {
        using var tracker = Create();
        _status.Publish(At(0));
        await tracker.OnSamplesAsync([Sample(1)]);
        _published.Clear();

        // Half-metre offsets keep the floating point away from whole-metre edges
        _status.Publish(At(100.2));
        _status.Publish(At(100.7));   // same whole metre: nothing published
        _status.Publish(At(499.5));
        _status.Publish(At(500.3));   // clear
        _status.Publish(At(500.8));   // same metre, still clear
        _status.Publish(At(650.5));
        _status.Publish(At(450.5));   // back inside the range
        _status.Publish(At(520.5));   // clear again: not said twice

        Assert.Equal(new long[] { 100, 499, 500, 650, 450, 520 },
            _published.Select(p => (long)Math.Floor(p!.NearestDistance!.Value)));
        Assert.Equal(new[] { false, false, true, true, false, true }, _published.Select(p => p!.IsClear));
        Assert.Equal(new[] { "Clear to sample Stratum Tectonicas." }, _speech.Said);
    }

    [Fact]
    public async Task SecondSample_AddsAPin_AndMeasuresToTheNearest()
    {
        using var tracker = Create();
        _status.Publish(At(0));
        await tracker.OnSamplesAsync([Sample(1)]);
        _status.Publish(At(600));
        await tracker.OnSamplesAsync([Sample(2)]);

        Assert.Equal(2, tracker.Current!.Samples);
        Assert.False(tracker.Current.IsClear);

        // 300 m from both pins: too close to each
        _status.Publish(At(300));
        Assert.Equal(300, tracker.Current.NearestDistance!.Value, 6);
        Assert.False(tracker.Current.IsClear);

        _status.Publish(At(1_200));
        Assert.Equal(600, tracker.Current.NearestDistance!.Value, 6);
        Assert.True(tracker.Current.IsClear);

        // Said once for the first sample's range, once for the second's
        Assert.Equal(2, _speech.Said.Count);
    }

    [Fact]
    public async Task ThirdSample_EndsTracking()
    {
        using var tracker = Create();
        _status.Publish(At(0));
        await tracker.OnSamplesAsync([Sample(1), Sample(2), Sample(3)]);

        Assert.Null(tracker.Current);
        Assert.Null(_published[^1]);

        // Not sampling: positions are only remembered
        _published.Clear();
        _status.Publish(At(800));
        Assert.Empty(_published);
    }

    [Fact]
    public async Task AnotherSpecies_StartsOver()
    {
        using var tracker = Create();
        _status.Publish(At(0));
        await tracker.OnSamplesAsync([Sample(1), Sample(2)]);
        _status.Publish(At(1_000));

        await tracker.OnSamplesAsync([Sample(1, Bacterium, "Bacterium Aurasus")]);

        Assert.Equal("Bacterium Aurasus", tracker.Current!.Species);
        Assert.Equal(1, tracker.Current.Samples);
        Assert.Equal(0, tracker.Current.NearestDistance!.Value, 6);
    }

    [Fact]
    public async Task SecondSample_WithoutTheFirst_StartsFromIt()
    {
        // The assistant was started between two samples
        using var tracker = Create();
        _status.Publish(At(0));

        await tracker.OnSamplesAsync([Sample(2)]);

        Assert.Equal(2, tracker.Current!.Samples);
        Assert.Equal(0, tracker.Current.NearestDistance!.Value, 6);
    }

    [Fact]
    public async Task UnknownPosition_HasNoDistance_UntilStatusGivesOne()
    {
        using var tracker = Create();

        await tracker.OnSamplesAsync([Sample(1)]);
        Assert.Null(tracker.Current!.NearestDistance);
        Assert.False(tracker.Current.IsClear);

        // No pin was taken, so later positions can't be measured either
        _status.Publish(At(800));
        Assert.Null(tracker.Current.NearestDistance);
    }

    [Fact]
    public async Task LeavingTheSurface_LosesTheDistance_ButKeepsThePins()
    {
        using var tracker = Create();
        _status.Publish(At(0));
        await tracker.OnSamplesAsync([Sample(1)]);

        _status.Publish(new GameStatus(DateTimeOffset.UtcNow, 0, 0, null, null, null, null));
        Assert.Null(tracker.Current!.NearestDistance);

        _status.Publish(At(700));
        Assert.Equal(700, tracker.Current.NearestDistance!.Value, 6);
    }

    [Fact]
    public async Task AnotherBody_DropsTheSpecies()
    {
        using var tracker = Create();
        _status.Publish(At(0));
        await tracker.OnSamplesAsync([Sample(1)]);

        _status.Publish(At(0, "Byeia Aod ZB-F c11-8 3"));

        Assert.Null(tracker.Current);
        Assert.Null(_published[^1]);
    }

    [Fact]
    public async Task UnknownSpecies_HasNoRange_AndIsNeverClear()
    {
        using var tracker = Create();
        _status.Publish(At(0));
        await tracker.OnSamplesAsync([Sample(1, "$Unknown;", "Bacterium Novum")]);

        _status.Publish(At(5_000));

        Assert.Null(tracker.Current!.ColonyRange);
        Assert.False(tracker.Current.IsClear);
        Assert.Empty(_speech.Said);
    }

    [Fact]
    public async Task CompletedSample_DoesNotReadTheCatalog()
    {
        using var tracker = Create();

        await tracker.OnSamplesAsync([Sample(3)]);

        Assert.Equal(0, _catalog.Reads);
        Assert.Empty(_published);
    }

    [Fact]
    public void StartsFromTheCurrentStatus_AndUnsubscribesOnDispose()
    {
        _status.Publish(At(0));
        var tracker = Create();
        Assert.Equal(1, _status.Subscribers);

        tracker.Apply(Sample(1), 500);
        Assert.Equal(0, tracker.Current!.NearestDistance!.Value, 6);

        tracker.Dispose();
        Assert.Equal(0, _status.Subscribers);
    }
}
