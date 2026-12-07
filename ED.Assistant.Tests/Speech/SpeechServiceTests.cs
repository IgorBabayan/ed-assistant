using ED.Assistant.Application.Path;
using ED.Assistant.Application.Settings;
using ED.Assistant.Application.Speech;
using ED.Assistant.Domain.Config;
using ED.Assistant.Plugins;
using ED.Assistant.Tests.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Tests.Speech;

public sealed class SpeechServiceTests
{
    [Fact]
    public void Say_WithoutEngines_NeverReadsSettings()
    {
        var reads = 0;
        using var service = new SpeechService([], () =>
        {
            reads++;
            return new VoiceSettings();
        });

        service.Say("Hello");

        Assert.False(service.IsEnabled);
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task Say_SpeaksWithTheSavedEngineAndOptions()
    {
        var engine = new FakeSpeechEngine("fake");
        using var service = new SpeechService([engine], () => new VoiceSettings
        {
            EngineId = "fake", VoiceId = "voice-1", Rate = 3, Volume = 40
        });

        service.Say("Undiscovered system");
        await engine.WaitFinishedAsync();

        var (text, options) = Assert.Single(engine.Spoken);
        Assert.Equal("Undiscovered system", text);
        Assert.Equal(new SpeechOptions("voice-1", 3, 40), options);
    }

    [Fact]
    public async Task Say_ClampsOutOfRangeSettings()
    {
        var engine = new FakeSpeechEngine("fake");
        using var service = new SpeechService([engine], () => new VoiceSettings { Rate = 99, Volume = -5 });

        service.Say("Hello");
        await engine.WaitFinishedAsync();

        var (_, options) = Assert.Single(engine.Spoken);
        Assert.Equal(SpeechOptions.MaxRate, options.Rate);
        Assert.Equal(SpeechOptions.MinVolume, options.Volume);
    }

    [Fact]
    public async Task Say_WhenDisabled_SpeaksNothing()
    {
        var engine = new FakeSpeechEngine("fake");
        using var service = new SpeechService([engine], () => new VoiceSettings { Enabled = false });

        service.Say("Hello");
        await Task.Delay(100);

        Assert.False(service.IsEnabled);
        Assert.Empty(engine.Spoken);
    }

    [Fact]
    public async Task StopAll_CancelsCurrentSpeechAndClearsTheQueue()
    {
        var engine = new FakeSpeechEngine("fake") { Hold = true };
        using var service = new SpeechService([engine], () => new VoiceSettings());

        service.Say("first");
        await engine.WaitStartedAsync();

        // Queued behind "first", which is still being spoken
        service.Say("later", SpeechPriority.Low);
        service.Say("sooner");
        engine.Hold = false;
        service.StopAll(); // ends "first" and drops the queue...
        service.Say("after stop"); // ...so only this one follows

        await engine.WaitFinishedAsync(2);

        Assert.Equal(new[] { "first" }, engine.Cancelled);
        Assert.Equal(new[] { "after stop" }, engine.Spoken.Select(s => s.Text));
    }

    [Fact]
    public async Task Say_HighPriority_InterruptsLessImportantSpeech()
    {
        var engine = new FakeSpeechEngine("fake") { Hold = true };
        using var service = new SpeechService([engine], () => new VoiceSettings());

        service.Say("Sample 1 of 3 logged");
        await engine.WaitStartedAsync();

        engine.Hold = false;
        service.Say("Fuel low", SpeechPriority.High);
        await engine.WaitFinishedAsync(2);

        Assert.Equal(new[] { "Sample 1 of 3 logged" }, engine.Cancelled);
        Assert.Equal(new[] { "Fuel low" }, engine.Spoken.Select(s => s.Text));
    }

    [Fact]
    public async Task Say_TextBeingSpoken_IsNotQueuedAgain()
    {
        var engine = new FakeSpeechEngine("fake") { Hold = true };
        using var service = new SpeechService([engine], () => new VoiceSettings());

        service.Say("Undiscovered system");
        await engine.WaitStartedAsync();
        service.Say("Undiscovered system");
        service.Say("next");

        engine.Hold = false;
        service.StopAll();
        await engine.WaitFinishedAsync();

        // "next" was cleared by StopAll; the duplicate was never queued
        await Task.Delay(100);
        Assert.Equal(new[] { "Undiscovered system" }, engine.Cancelled);
        Assert.Empty(engine.Spoken);
    }

    [Fact]
    public async Task Apply_Disabled_StopsCurrentSpeech()
    {
        var engine = new FakeSpeechEngine("fake") { Hold = true };
        using var service = new SpeechService([engine], () => new VoiceSettings());

        service.Say("Hello");
        await engine.WaitStartedAsync();

        service.Apply(new VoiceSettings { Enabled = false });
        await engine.WaitFinishedAsync();

        Assert.Equal(new[] { "Hello" }, engine.Cancelled);
        Assert.False(service.IsEnabled);
    }

    [Fact]
    public async Task Say_FailingEngine_DoesNotStopLaterAnnouncements()
    {
        var failing = new ThrowingEngine();
        using var service = new SpeechService([failing], () => new VoiceSettings());

        service.Say("one");
        service.Say("two");

        await failing.WaitCallsAsync(2);
    }

    [Fact]
    public async Task TestAsync_SpeaksWithTheGivenOptions()
    {
        var engine = new FakeSpeechEngine("fake");
        using var service = new SpeechService([engine], () => new VoiceSettings { Enabled = false });

        await service.TestAsync(engine, "Voice check", new SpeechOptions("v", 50, 70));

        var (text, options) = Assert.Single(engine.Spoken);
        Assert.Equal("Voice check", text);
        Assert.Equal(new SpeechOptions("v", SpeechOptions.MaxRate, 70), options);
    }

    [Fact]
    public void SelectEngine_PrefersTheSavedAvailableEngine()
    {
        var first = new FakeSpeechEngine("first");
        var saved = new FakeSpeechEngine("saved");

        Assert.Same(saved, SpeechService.SelectEngine([first, saved], "saved"));
    }

    [Fact]
    public void SelectEngine_FallsBackToTheFirstAvailableEngine()
    {
        var missing = new FakeSpeechEngine("missing", isAvailable: false);
        var available = new FakeSpeechEngine("available");
        var saved = new FakeSpeechEngine("saved", isAvailable: false);

        Assert.Same(available, SpeechService.SelectEngine([missing, available, saved], "saved"));
        Assert.Same(available, SpeechService.SelectEngine([missing, available], null));
    }

    [Fact]
    public void SelectEngine_NeverFallsBackToAnEngineThatIsNotReady()
    {
        // e.g. the neural engine before a voice model is installed: it would only stay silent
        var waiting = new FakeSpeechEngine("waiting") { IsReady = false };
        var ready = new FakeSpeechEngine("ready");

        Assert.Same(ready, SpeechService.SelectEngine([waiting, ready], null));
        Assert.Same(ready, SpeechService.SelectEngine([waiting, ready], "uninstalled"));
        Assert.Null(SpeechService.SelectEngine([waiting], null));
    }

    [Fact]
    public void SelectEngine_ChosenEngine_IsUsedEvenIfNotReady()
    {
        // The user picked it: its own error ("no voice model installed") says what is missing
        var waiting = new FakeSpeechEngine("waiting") { IsReady = false };

        Assert.Same(waiting, SpeechService.SelectEngine([new FakeSpeechEngine("other"), waiting], "waiting"));
    }

    [Fact]
    public void SelectEngine_SkipsEnginesWhoseAvailabilityCheckThrows()
    {
        var available = new FakeSpeechEngine("available");

        Assert.Same(available, SpeechService.SelectEngine([new BrokenAvailabilityEngine(), available], null));
        Assert.Null(SpeechService.SelectEngine([new FakeSpeechEngine("x", isAvailable: false)], null));
    }

    [Fact]
    public void IsEnabled_UnreadableSettings_FallBackToDefaults()
    {
        using var service = new SpeechService([new FakeSpeechEngine("fake")], () => throw new IOException("locked"));

        Assert.True(service.IsEnabled);
    }

    [Fact]
    public async Task RepeatLast_SaysTheLastAnnouncementAgain()
    {
        var engine = new FakeSpeechEngine("fake");
        using var service = new SpeechService([engine], () => new VoiceSettings { EngineId = "fake" });
        Assert.Null(service.LastAnnouncement);
        service.RepeatLast(); // nothing said yet: nothing to repeat

        service.Say("Undiscovered system");
        await engine.WaitFinishedAsync();
        service.RepeatLast();
        await engine.WaitFinishedAsync();

        Assert.Equal(new[] { "Undiscovered system", "Undiscovered system" }, engine.Spoken.Select(s => s.Text).ToArray());
        Assert.Equal("Undiscovered system", service.LastAnnouncement);
    }

    [Fact]
    public void RepeatLast_VoiceOff_SaysNothing()
    {
        var engine = new FakeSpeechEngine("fake");
        using var service = new SpeechService([engine], () => new VoiceSettings { EngineId = "fake", Enabled = false });

        service.RepeatLast();

        Assert.Empty(engine.Spoken);
    }

    [Fact]
    public async Task SetEngines_AnEngineThatIsGone_StopsItsUtteranceAtOnce()
    {
        var engine = new FakeSpeechEngine("fake") { Hold = true };
        using var service = new SpeechService([engine], () => new VoiceSettings());
        service.Say("Sample 1 of 3 logged");
        await engine.WaitStartedAsync();

        // Its plugin was unloaded: it is about to be disposed
        service.SetEngines([]);
        await engine.WaitFinishedAsync();

        Assert.Equal(new[] { "Sample 1 of 3 logged" }, engine.Cancelled);
        Assert.Empty(service.Engines);
        Assert.False(service.IsEnabled);
    }

    [Fact]
    public async Task SetEngines_AnEngineThatStays_KeepsSpeaking()
    {
        var engine = new FakeSpeechEngine("fake") { Hold = true };
        using var service = new SpeechService([engine], () => new VoiceSettings());
        service.Say("Undiscovered system");
        await engine.WaitStartedAsync();

        service.SetEngines([engine, new FakeSpeechEngine("other")]);
        await Task.Delay(50);

        Assert.Empty(engine.Cancelled);
        engine.Hold = false;
        service.StopAll();
        await engine.WaitFinishedAsync();
    }

    [Fact]
    public async Task SetEngines_ANewEngine_SpeaksTheNextAnnouncement()
    {
        using var service = new SpeechService([], () => new VoiceSettings());
        service.Say("Nobody hears this");

        var engine = new FakeSpeechEngine("fake");
        service.SetEngines([engine]);
        service.Say("Undiscovered system");
        await engine.WaitFinishedAsync();

        Assert.Equal(new[] { "Undiscovered system" }, engine.Spoken.Select(s => s.Text));
        Assert.True(service.IsEnabled);
    }

    [Fact]
    public async Task FollowsTheEnginesOfTheRunningPlugins()
    {
        var folder = Directory.CreateTempSubdirectory("ed-assistant-speech-");
        try
        {
            var root = Path.Combine(folder.FullName, "plugins");
            PluginTestFiles.CreateInstalledPlugin(root);
            var engine = new FakeSpeechEngine("plugin-voice");
            using var runtime = RuntimeTestPlugins.CreateRuntime(PluginCatalog.Create(root),
                _ => [new TestPlugin("voice", (s, _) => s.AddSingleton<ITextToSpeechEngine>(_ => engine))]);
            using var service = new SpeechService(runtime, new SettingsStorage(), new Paths(folder.FullName));
            Assert.Empty(service.Engines);

            await runtime.LoadAsync(PluginTestFiles.Key);
            Assert.Same(engine, Assert.Single(service.Engines));

            await runtime.UnloadAsync(PluginTestFiles.Key);
            Assert.Empty(service.Engines);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private sealed class Paths(string folder) : IPathFinder
    {
        public string GetPathToLogs() => folder;
        public string GetConfigPath() => Path.Combine(folder, "config.json");
    }

    private sealed class ThrowingEngine : ITextToSpeechEngine
    {
        private readonly SemaphoreSlim _calls = new(0);

        public string Id => "throwing";
        public string Name => "Throwing";
        public bool IsAvailable => true;

        public Task<IReadOnlyList<SpeechVoice>> GetVoicesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SpeechVoice>>([]);

        public Task SpeakAsync(string text, SpeechOptions options, CancellationToken cancellationToken = default)
        {
            _calls.Release();
            throw new InvalidOperationException("speaker unplugged");
        }

        public async Task WaitCallsAsync(int count)
        {
            for (var i = 0; i < count; i++)
                Assert.True(await _calls.WaitAsync(TimeSpan.FromSeconds(5)), $"Only {i} of {count} calls arrived.");
        }
    }

    private sealed class BrokenAvailabilityEngine : ITextToSpeechEngine
    {
        public string Id => "broken";
        public string Name => "Broken";
        public bool IsAvailable => throw new InvalidOperationException("plugin bug");

        public Task<IReadOnlyList<SpeechVoice>> GetVoicesAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task SpeakAsync(string text, SpeechOptions options, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
