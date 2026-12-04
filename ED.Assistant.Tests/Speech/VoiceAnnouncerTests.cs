using ED.Assistant.Application.Catalog;
using ED.Assistant.Application.Evaluation;
using ED.Assistant.Application.Exobiology;
using ED.Assistant.Application.Route;
using ED.Assistant.Domain.Route;
using ED.Assistant.Application.Notifications;
using ED.Assistant.Application.Speech;
using ED.Assistant.Domain.Config;
using ED.Assistant.Domain.Types;
using ED.Assistant.Plugins;
using Genus = ED.Assistant.Data.Biology.Genus;

namespace ED.Assistant.Tests.Speech;

/// <summary>In-game events reach the chosen voice, worded by the templates of Settings → Voice.</summary>
public sealed class VoiceAnnouncerTests
{
    private const string System = "Byeia Aod ZB-F c11-8";
    private const string Tectonicas = "$Codex_Ent_Stratum_07_Name;";

    private sealed class RecordingSpeech : ISpeechService
    {
        public List<(string Text, SpeechPriority Priority)> Said { get; } = [];
        public bool IsEnabled => true;
        public void Say(string text, SpeechPriority priority = SpeechPriority.Normal) => Said.Add((text, priority));
        public void StopAll() { }
    }

    private sealed class Catalog : IGenusCatalog
    {
        public Task<IReadOnlyList<Genus>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Genus>>(
            [
                new Genus { Id = 2508, Name = "Stratum Tectonicas", Value = 19_010_800, CodexType = "s", CodexName = Tectonicas, Distance = 500 }
            ]);

        public Task<IReadOnlyDictionary<string, Genus>> GetByCodexNameAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, Genus>>(new Dictionary<string, Genus>());
    }

    private readonly RecordingSpeech _speech = new();
    private VoiceSettings _settings = new();

    private VoiceAnnouncer Create() => new(_speech, () => _settings, new Catalog());

    private static SampleAlert Sample(int samples, bool firstFootfall = false) =>
        new(1, 5, "Stratum Tectonicas", samples, Tectonicas, System + " 2 a", firstFootfall);

    [Theory]
    [InlineData(1, "Stratum Tectonicas. First sample logged. Take the next one at least 500 metres away.")]
    [InlineData(2, "Stratum Tectonicas. Second sample. One more, at least 500 metres away.")]
    [InlineData(3, "Stratum Tectonicas analysed. All three samples collected, worth 19 million credits.")]
    public async Task Sample_SaysTheProgressAndTheColonyRange(int samples, string text)
    {
        await Create().AnnounceAsync(Sample(samples), System);

        var said = Assert.Single(_speech.Said);
        Assert.Equal(text, said.Text);
        Assert.Equal(samples == 3 ? SpeechPriority.High : SpeechPriority.Normal, said.Priority);
    }

    [Theory]
    [InlineData(4, "Low fuel. Enough for 2 jumps, next scoopable star in 4 jumps.")]
    [InlineData(1, "Low fuel. Enough for 0 jumps, next scoopable star in 1 jump.")]
    [InlineData(null, "Low fuel. Enough for 2 jumps, next scoopable star not on the route.")]
    public void FuelLow_SaysHowFarTheNextScoopableStarIs(int? toScoopable, string expected)
    {
        var colonia = new NavRouteEntry("Colonia", 3238296097059, "K", -9530.5, -910.28, 19808.13);
        var fuel = toScoopable == 1 ? 0 : 2;
        Create().FuelLow(new RouteProgress(colonia, 23, 812, [colonia], toScoopable, fuel));

        var said = Assert.Single(_speech.Said);
        Assert.Equal(expected, said.Text);
        Assert.Equal(SpeechPriority.High, said.Priority);
    }

    private sealed class Unsold(decimal? value) : IUnsoldDataService
    {
        public decimal? UnsoldOrganicValue => value;
        public decimal CollectedSince(DateTime start) => 0;
        public event EventHandler? Changed { add { } remove { } }
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task HullDamage_SaysTheUnsoldDataAtRisk()
    {
        var voice = new VoiceAnnouncer(_speech, () => _settings, new Catalog(), new Unsold(120_400_000));

        await voice.AnnounceAsync(new HullDamageAlert(1, 0.384), System);

        var said = Assert.Single(_speech.Said);
        Assert.Equal("Hull at 38 percent. 120.4 million credits of unsold organic data on board.", said.Text);
        Assert.Equal(SpeechPriority.High, said.Priority);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task HullDamage_WithNothingToLose_SaysOnlyTheHull(int? value)
    {
        await new VoiceAnnouncer(_speech, () => _settings, new Catalog(), new Unsold(value)).AnnounceAsync(new HullDamageAlert(1, 0.2), System);
        await Create().AnnounceAsync(new HullDamageAlert(1, 0.2), System);   // no unsold service at all

        Assert.Equal(2, _speech.Said.Count);
        Assert.All(_speech.Said, said =>
        {
            Assert.Equal("Hull at 20 percent.", said.Text);
            Assert.Equal(SpeechPriority.High, said.Priority);
        });
    }

    [Fact]
    public void ClearToSample_IsSpokenWithHighPriority()
    {
        Create().ClearToSample(new SampleProgress("Stratum Tectonicas", Tectonicas, System + " 2 a", 1, 500, 512));

        var said = Assert.Single(_speech.Said);
        Assert.Equal("Clear to sample Stratum Tectonicas.", said.Text);
        Assert.Equal(SpeechPriority.High, said.Priority);
    }

    [Fact]
    public void ClearToSample_CanBeReworded_OrMuted()
    {
        var progress = new SampleProgress("Stratum Tectonicas", Tectonicas, "", 2, 500, 600);
        _settings = new VoiceSettings
        {
            Templates = new Dictionary<string, string> { [VoiceTemplates.ClearToSample] = "Go: {genus}, {remaining} left, range {distance}." }
        };
        Create().ClearToSample(progress);

        _settings = new VoiceSettings { MutedAnnouncements = [VoiceTemplates.ClearToSample] };
        Create().ClearToSample(progress);

        Assert.Equal(new[] { "Go: Stratum, 1 left, range 500 metres." }, _speech.Said.Select(s => s.Text));
    }

    [Fact]
    public async Task CompletedSample_OnAFirstFootfall_IsWorthFiveTimesMore()
    {
        await Create().AnnounceAsync(Sample(3, firstFootfall: true), System);

        Assert.Contains("worth 95.1 million credits", Assert.Single(_speech.Said).Text);
    }

    [Fact]
    public async Task UnknownSpecies_StillSaysTheSample()
    {
        await Create().AnnounceAsync(new SampleAlert(1, 5, "Bacterium Novum", 1, "$Unknown;"), System);

        Assert.Equal("Bacterium Novum. First sample logged. Take the next one at least the colony range away.", Assert.Single(_speech.Said).Text);
    }

    [Fact]
    public async Task UndiscoveredSystem_IsSaidOncePerSystem()
    {
        var voice = Create();

        await voice.AnnounceAsync(new UndiscoveredSystemAlert(1, System, "M"), System);
        await voice.AnnounceAsync(new UndiscoveredSystemAlert(1, System, "M"), System);

        Assert.Equal(new[] { $"Undiscovered system. {System} has never been visited." }, _speech.Said.Select(s => s.Text));
        Assert.Equal(SpeechPriority.High, _speech.Said[0].Priority);
    }

    [Fact]
    public async Task FirstFootfall_UsesTheShortBodyName_OncePerBody()
    {
        var voice = Create();

        await voice.AnnounceAsync(new FirstFootfallAlert(1, 5, System + " 2 a"), System);
        await voice.AnnounceAsync(new FirstFootfallAlert(1, 5, System + " 2 a"), System);

        Assert.Equal(new[] { "First footfall on body 2 a. Biological samples here are worth five times more." },
            _speech.Said.Select(s => s.Text));
    }

    [Fact]
    public async Task SavedTemplate_ReplacesTheDefault_AndEmptyIsSilent()
    {
        _settings = new VoiceSettings
        {
            Templates = new Dictionary<string, string>
            {
                [VoiceTemplates.FirstSample] = "{genus} one of three, next in {DISTANCE}",
                [VoiceTemplates.FirstFootfall] = ""
            }
        };
        var voice = Create();

        await voice.AnnounceAsync(Sample(1), System);
        await voice.AnnounceAsync(new FirstFootfallAlert(1, 5, "B5"), System);

        Assert.Equal(new[] { "Stratum one of three, next in 500 metres" }, _speech.Said.Select(s => s.Text));
    }

    [Theory]
    [InlineData(VoiceTemplates.FirstSample)]
    [InlineData(VoiceTemplates.SecondSample)]
    [InlineData(VoiceTemplates.SampleComplete)]
    public async Task SampleTemplates_CanSayTheSystem(string key)
    {
        _settings = new VoiceSettings
        {
            Templates = new Dictionary<string, string> { [key] = "{species} on {body} in {system}." }
        };
        var samples = key == VoiceTemplates.FirstSample ? 1 : key == VoiceTemplates.SecondSample ? 2 : 3;

        await Create().AnnounceAsync(Sample(samples), System);

        Assert.Equal($"Stratum Tectonicas on body 2 a in {System}.", Assert.Single(_speech.Said).Text);
        Assert.Contains("system", VoiceTemplates.Get(key).Placeholders);
    }

    [Fact]
    public async Task MutedAnnouncements_AreNotSpoken_AndOthersAre()
    {
        _settings = new VoiceSettings
        {
            MutedAnnouncements = [VoiceTemplates.FirstSample, VoiceTemplates.UndiscoveredSystem]
        };
        var voice = Create();

        await voice.AnnounceAsync(Sample(1), System);
        await voice.AnnounceAsync(new UndiscoveredSystemAlert(1, System, "M"), System);
        await voice.AnnounceAsync(Sample(2), System);

        Assert.Equal(new[] { "Stratum Tectonicas. Second sample. One more, at least 500 metres away." },
            _speech.Said.Select(s => s.Text));
    }

    [Fact]
    public async Task MutedSample_DoesNotReadTheCatalog()
    {
        _settings = new VoiceSettings { MutedAnnouncements = [VoiceTemplates.SampleComplete] };
        var catalog = new CountingCatalog();
        var voice = new VoiceAnnouncer(_speech, () => _settings, catalog);

        await voice.AnnounceAsync(Sample(3), System);

        Assert.Empty(_speech.Said);
        Assert.Equal(0, catalog.Reads);
    }

    private sealed class CountingCatalog : IGenusCatalog
    {
        public int Reads { get; private set; }

        public Task<IReadOnlyList<Genus>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult<IReadOnlyList<Genus>>([]);
        }

        public Task<IReadOnlyDictionary<string, Genus>> GetByCodexNameAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, Genus>>(new Dictionary<string, Genus>());
    }

    [Fact]
    public void BiologicalSignals_UseTheShortBodyName()
    {
        var voice = Create();

        voice.BiologicalSignals(new BioAlert(1, 4, System + " 2 a", 3, null), System);
        voice.BiologicalSignals(new BioAlert(1, 4, System + " 3", 1, ["Bacterium", "Stratum"]), System);

        Assert.Equal(new[]
        {
            "3 biological signals on body 2 a.",
            "1 biological signal on body 3: Bacterium, Stratum."
        }, _speech.Said.Select(s => s.Text));
    }

    [Theory]
    [InlineData("Sol 3", "Sol", "body 3")]
    [InlineData("Earth", "Sol", "Earth")]
    [InlineData("Sol", "Sol", "Sol")]
    [InlineData("Byeia Aod 2", null, "Byeia Aod 2")]
    [InlineData("", "Sol", "this body")]
    public void SpokenBodyName(string body, string? system, string spoken)
        => Assert.Equal(spoken, VoiceAnnouncer.SpokenBodyName(body, system));

    [Theory]
    [InlineData(null, "an unknown amount")]
    [InlineData(850_000d, "850,000 credits")]
    [InlineData(19_010_800d, "19 million credits")]
    [InlineData(1_250_000_000d, "1.3 billion credits")]
    public void SpokenCredits(double? credits, string spoken)
        => Assert.Equal(spoken, VoiceAnnouncer.SpokenCredits((decimal?)credits));

    [Fact]
    public async Task Sample_IsSpokenByTheEngineChosenInSettings()
    {
        var engine = new FakeSpeechEngine("windows");
        using var speech = new SpeechService([engine], () => new VoiceSettings { Enabled = true, EngineId = "windows" });

        await new VoiceAnnouncer(speech, () => speech.CurrentSettings, new Catalog()).AnnounceAsync(Sample(2), System);
        await engine.WaitFinishedAsync();

        Assert.Equal("Stratum Tectonicas. Second sample. One more, at least 500 metres away.", Assert.Single(engine.Spoken).Text);
    }

    [Fact]
    public async Task VoiceOff_SaysNothing()
    {
        var engine = new FakeSpeechEngine("windows");
        using var speech = new SpeechService([engine], () => new VoiceSettings { Enabled = false });

        await new VoiceAnnouncer(speech).AnnounceAsync(Sample(3), System);

        Assert.False(speech.IsEnabled);
        Assert.Empty(engine.Spoken);
    }
}
