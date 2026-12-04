using ED.Assistant.Application.Speech;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.ViewModels.Settings;
using ED.Assistant.Tests.Speech;

namespace ED.Assistant.Tests.Presentation;

public sealed class VoiceSettingsViewModelTests
{
    private readonly FakeSpeechEngine _first = new("first")
    {
        Voices = [new SpeechVoice("f1", "Freya", "en-GB")]
    };

    private readonly FakeSpeechEngine _second = new("second")
    {
        Voices = [new SpeechVoice("s1", "Sam"), new SpeechVoice("s2", "Alex", "en-US")]
    };

    private readonly FakeSpeechEngine _missing = new("missing", isAvailable: false);

    [Fact]
    public void Engines_ListsOnlyEnginesAvailableOnThisMachine()
    {
        using var vm = CreateViewModel();

        Assert.Equal(new[] { "first", "second" }, vm.Engines.Select(e => e.Engine.Id));
        Assert.True(vm.HasEngines);
    }

    [Fact]
    public void Engines_NoneInstalled()
    {
        using var vm = new VoiceSettingsViewModel(new SpeechService([], () => new VoiceSettings()));

        vm.Load(new VoiceSettings());

        Assert.False(vm.HasEngines);
        Assert.Null(vm.SelectedEngine);
        Assert.False(vm.TestCommand.CanExecute(null));
    }

    [Fact]
    public async Task Summary_ShowsTheStateEngineAndVolume()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings { EngineId = "second", Volume = 60, Enabled = true });
        await vm.VoicesLoading;

        Assert.Equal("Announcements ON · Fake second · Vol 60", vm.Summary);

        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.IsEnabled = false;
        vm.Volume = 35;

        Assert.Equal("Announcements OFF · Fake second · Vol 35", vm.Summary);
        Assert.Equal(2, changed.Count(name => name == nameof(VoiceSettingsViewModel.Summary)));
    }

    [Fact]
    public void Summary_WithoutEngines()
    {
        using var vm = new VoiceSettingsViewModel(new SpeechService([], () => new VoiceSettings()));

        vm.Load(new VoiceSettings());

        Assert.Equal("No text-to-speech engine installed", vm.Summary);
    }

    [Fact]
    public void Options_ShowTheirNameInComboBoxes()
    {
        Assert.Equal("Freya", new SpeechVoiceOption("f1", "Freya").ToString());
        Assert.Equal("Fake first", new SpeechEngineOption(_first).ToString());
    }

    [Fact]
    public void Templates_LoadTheSavedWording_AndSaveOnlyChanges()
    {
        using var vm = CreateViewModel();

        vm.Load(new VoiceSettings
        {
            Templates = new Dictionary<string, string> { [VoiceTemplates.FirstFootfall] = "Boots on {body}!" }
        });

        var footfall = vm.Templates.Single(t => t.Key == VoiceTemplates.FirstFootfall);
        Assert.Equal("Boots on {body}!", footfall.Text);
        Assert.False(footfall.IsDefault);
        Assert.All(vm.Templates.Where(t => t.Key != VoiceTemplates.FirstFootfall), t => Assert.True(t.IsDefault));

        vm.Templates.Single(t => t.Key == VoiceTemplates.UndiscoveredSystem).Text = "";

        var saved = vm.Build().Templates!;
        Assert.Equal(2, saved.Count);
        Assert.Equal("Boots on {body}!", saved[VoiceTemplates.FirstFootfall]);
        Assert.Equal("", saved[VoiceTemplates.UndiscoveredSystem]);
    }

    [Fact]
    public void Templates_LoadAndSaveTheMutedAnnouncements()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings { MutedAnnouncements = [VoiceTemplates.FirstFootfall] });

        Assert.False(vm.Templates.Single(t => t.Key == VoiceTemplates.FirstFootfall).IsEnabled);
        Assert.All(vm.Templates.Where(t => t.Key != VoiceTemplates.FirstFootfall), t => Assert.True(t.IsEnabled));

        vm.Templates.Single(t => t.Key == VoiceTemplates.FirstFootfall).IsEnabled = true;
        vm.Templates.Single(t => t.Key == VoiceTemplates.SecondSample).IsEnabled = false;

        var saved = vm.Build();
        Assert.Equal(new[] { VoiceTemplates.SecondSample }, saved.MutedAnnouncements);
        // Muting keeps the wording
        Assert.Null(saved.Templates);
    }

    [Fact]
    public void Templates_NoneMuted_SavesNoList()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings { MutedAnnouncements = [VoiceTemplates.FirstSample] });

        vm.Templates.Single(t => t.Key == VoiceTemplates.FirstSample).IsEnabled = true;

        Assert.Null(vm.Build().MutedAnnouncements);
    }

    [Fact]
    public async Task TestTemplate_SaysAMutedAnnouncementToo()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings { EngineId = "first", MutedAnnouncements = [VoiceTemplates.UndiscoveredSystem] });
        await vm.VoicesLoading;

        await vm.TestTemplateCommand.ExecuteAsync(vm.Templates.Single(t => t.Key == VoiceTemplates.UndiscoveredSystem));

        Assert.Single(_first.Spoken);
    }

    [Fact]
    public void Templates_ResetToTheDefault()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings());
        var sample = vm.Templates.Single(t => t.Key == VoiceTemplates.FirstSample);

        sample.Text = "changed";
        sample.ResetCommand.Execute(null);

        Assert.True(sample.IsDefault);
        Assert.Null(vm.Build().Templates);
        Assert.Equal("Stratum Tectonicas. First sample logged. Take the next one at least 500 metres away.", sample.Preview);
    }

    [Fact]
    public async Task TestTemplate_SaysTheExample()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings { EngineId = "first" });
        await vm.VoicesLoading;

        await vm.TestTemplateCommand.ExecuteAsync(vm.Templates.Single(t => t.Key == VoiceTemplates.UndiscoveredSystem));

        Assert.Equal("Undiscovered system. Byeia Aod ZB-F c11-8 has never been visited.", Assert.Single(_first.Spoken).Text);
    }

    [Fact]
    public async Task Load_SelectsTheSavedEngineAndVoice()
    {
        using var vm = CreateViewModel();

        vm.Load(new VoiceSettings { EngineId = "second", VoiceId = "s2", Rate = -4, Volume = 60, Enabled = false });
        await vm.VoicesLoading;

        Assert.Same(_second, vm.SelectedEngine?.Engine);
        Assert.Equal("s2", vm.SelectedVoice?.Id);
        Assert.Equal(new[] { "System default", "Alex (en-US)", "Sam" }, vm.Voices.Select(v => v.Name));
        Assert.False(vm.IsEnabled);
        Assert.Equal(-4, vm.Rate);
        Assert.Equal(60, vm.Volume);
    }

    [Fact]
    public void Build_WhileVoicesAreLoading_KeepsTheSavedVoice()
    {
        using var vm = CreateViewModel();

        vm.Load(new VoiceSettings { EngineId = "second", VoiceId = "s2" });

        Assert.Equal("s2", vm.Build().VoiceId);
    }

    [Fact]
    public async Task Load_AgainListsTheVoicesAgain_SoNewlyInstalledOnesShowUp()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings { EngineId = "first" });
        await vm.VoicesLoading;

        _first.Voices = [new SpeechVoice("f1", "Freya", "en-GB"), new SpeechVoice("f2", "Amy", "en-US")];
        vm.Load(new VoiceSettings { EngineId = "first", VoiceId = "f2" });
        await vm.VoicesLoading;

        Assert.Contains(vm.Voices, v => v.Id == "f2");
        Assert.Equal("f2", vm.SelectedVoice?.Id);
    }

    [Fact]
    public async Task Load_UninstalledVoice_FallsBackToTheDefault()
    {
        using var vm = CreateViewModel();

        vm.Load(new VoiceSettings { EngineId = "second", VoiceId = "removed" });
        await vm.VoicesLoading;

        Assert.Null(vm.SelectedVoice?.Id);
        Assert.Null(vm.Build().VoiceId);
    }

    [Fact]
    public async Task Load_UnavailableSavedEngine_FallsBackToTheFirstEngine()
    {
        using var vm = CreateViewModel();

        vm.Load(new VoiceSettings { EngineId = "missing", VoiceId = "x" });
        await vm.VoicesLoading;

        Assert.Same(_first, vm.SelectedEngine?.Engine);
        Assert.Equal("first", vm.Build().EngineId);
    }

    [Fact]
    public async Task ChangingTheEngine_StartsWithItsDefaultVoice()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings { EngineId = "second", VoiceId = "s2" });
        await vm.VoicesLoading;

        vm.SelectedEngine = vm.Engines.Single(e => e.Engine.Id == "first");
        await vm.VoicesLoading;

        var built = vm.Build();
        Assert.Equal("first", built.EngineId);
        Assert.Null(built.VoiceId);
    }

    [Fact]
    public async Task Build_ReturnsTheChoices_WithSlidersRounded()
    {
        using var vm = CreateViewModel();
        vm.Load(new VoiceSettings { EngineId = "second" });
        await vm.VoicesLoading;

        vm.SelectedVoice = vm.Voices.Single(v => v.Id == "s1");
        vm.Rate = 2.6;
        vm.Volume = 49.6;
        vm.IsEnabled = true;

        var built = vm.Build();
        Assert.True(built.Enabled);
        Assert.Equal("second", built.EngineId);
        Assert.Equal("s1", built.VoiceId);
        Assert.Equal(3, built.Rate);
        Assert.Equal(50, built.Volume);
    }

    [Fact]
    public async Task Test_SpeaksWithTheUnsavedChoices()
    {
        using var vm = CreateViewModel(new VoiceSettings { Enabled = false });
        vm.Load(new VoiceSettings { EngineId = "first" });
        await vm.VoicesLoading;
        vm.SelectedVoice = vm.Voices.Single(v => v.Id == "f1");
        vm.Rate = 5;

        await vm.TestCommand.ExecuteAsync(null);

        var (text, options) = Assert.Single(_first.Spoken);
        Assert.Equal(VoiceSettingsViewModel.TestPhrase, text);
        Assert.Equal(new SpeechOptions("f1", 5, 100), options);
        Assert.False(vm.HasStatus);
    }

    private VoiceSettingsViewModel CreateViewModel(VoiceSettings? saved = null)
        => new(new SpeechService([_first, _missing, _second], () => saved ?? new VoiceSettings()));
}
