using System.Runtime.InteropServices;
using ED.Assistant.Plugins;
using ED.Assistant.Plugins.NeuralTextToSpeech;
using ED.Assistant.Plugins.NeuralTextToSpeech.Audio;
using ED.Assistant.Plugins.NeuralTextToSpeech.Settings;
using ED.Assistant.Plugins.NeuralTextToSpeech.Synthesis;
using ED.Assistant.Plugins.NeuralTextToSpeech.Voices;
using Microsoft.Extensions.DependencyInjection;

namespace ED.Assistant.Tests.Speech;

public sealed class NeuralVoicesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ed-voices-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // ───────────── Plugin ─────────────

    [Fact]
    public void Plugin_RegistersTheEngineAndCatalog_OnlyWhereItHasNativeLibraries()
    {
        var services = new ServiceCollection();
        new NeuralTextToSpeechPlugin().ConfigureServices(services, new Context(_root));

        var supported = SpeechTuning.IsCurrentPlatformSupported();
        Assert.Equal(supported, services.Any(d => d.ServiceType == typeof(ITextToSpeechEngine)));
        Assert.Equal(supported, services.Any(d => d.ServiceType == typeof(VoiceCatalog)));
    }

    [Fact]
    public void Plugin_KeepsVoicesInItsDataFolder()
    {
        var services = new ServiceCollection();
        new NeuralTextToSpeechPlugin().ConfigureServices(services, new Context(_root));
        if (!SpeechTuning.IsCurrentPlatformSupported())
            return;

        using var provider = services.BuildServiceProvider();
        Assert.Equal(Path.Combine(_root, "voices"), provider.GetRequiredService<VoiceCatalog>().Root);
        Assert.Equal(SherpaOnnxTextToSpeechEngine.EngineId, provider.GetRequiredService<ITextToSpeechEngine>().Id);
        Assert.NotNull(provider.GetRequiredService<NeuralVoicesSettingsViewModel>());
    }

    [Fact]
    public void Plugin_HasNoPages_AndASettingsTabWhereSupported()
    {
        var plugin = new NeuralTextToSpeechPlugin();

        Assert.Empty(plugin.GetPages());
        Assert.Equal(SpeechTuning.IsCurrentPlatformSupported() ? 1 : 0, plugin.GetSettingsPages().Count());
        Assert.All(plugin.GetSettingsPages(), p => Assert.Equal(typeof(NeuralVoicesSettingsViewModel), p.ViewModelType));
    }

    [Fact]
    public void Plugin_IdDiffersFromTheOtherSpeechPlugins()
    {
        IPlugin[] plugins =
        [
            new NeuralTextToSpeechPlugin(),
            new ED.Assistant.Plugins.WindowsTextToSpeech.WindowsTextToSpeechPlugin(),
            new ED.Assistant.Plugins.MacTextToSpeech.MacTextToSpeechPlugin(),
            new ED.Assistant.Plugins.LinuxTextToSpeech.LinuxTextToSpeechPlugin()
        ];

        Assert.Equal(plugins.Length, plugins.Select(p => p.Id).Distinct().Count());
    }

    // ───────────── Voice ids ─────────────

    [Theory]
    [InlineData("vits-piper-en_US-amy-low", 0, 1, "vits-piper-en_US-amy-low")]
    [InlineData("kokoro-en-v0_19", 3, 11, "kokoro-en-v0_19#3")]
    [InlineData("kokoro-en-v0_19", 0, 11, "kokoro-en-v0_19#0")]
    public void VoiceRef_Format(string key, int speaker, int count, string expected)
        => Assert.Equal(expected, VoiceRef.Format(key, speaker, count));

    [Theory]
    [InlineData("kokoro-en-v0_19#3", "kokoro-en-v0_19", 3)]
    [InlineData("vits-piper-en_US-amy-low", "vits-piper-en_US-amy-low", 0)]
    [InlineData("my#voice", "my#voice", 0)]        // not a speaker number
    [InlineData("#5", "#5", 0)]                    // no folder before it
    [InlineData("voice#-1", "voice#-1", 0)]
    public void VoiceRef_Parse(string id, string key, int speaker)
    {
        Assert.True(VoiceRef.TryParse(id, out var voice));
        Assert.Equal(new VoiceRef(key, speaker), voice);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void VoiceRef_Parse_DefaultVoice(string? id) => Assert.False(VoiceRef.TryParse(id, out _));

    // ───────────── Names ─────────────

    [Theory]
    [InlineData("vits-piper-en_US-amy-low", "en_US-amy-low", "en-US")]
    [InlineData("vits-piper-de_DE-thorsten-medium", "de_DE-thorsten-medium", "de-DE")]
    [InlineData("kokoro-en-v0_19", "kokoro-en-v0_19", "en")]
    [InlineData("kokoro-multi-lang-v1_0", "kokoro-multi-lang-v1_0", null)]
    [InlineData("vits-zh-aishell3", "zh-aishell3", "zh")]
    [InlineData("my voice", "my voice", null)]
    [InlineData("vits-", "vits-", null)]
    public void VoiceNames_DisplayNameAndCulture(string key, string name, string? culture)
    {
        Assert.Equal(name, VoiceNames.DisplayName(key));
        Assert.Equal(culture, VoiceNames.Culture(key));
    }

    // ───────────── Catalog ─────────────

    [Fact]
    public void Scan_MissingFolder_HasNoVoices()
        => Assert.Empty(VoiceCatalog.Scan(Path.Combine(_root, "nope")));

    [Fact]
    public void Scan_PiperModel_WithSharedLexicon()
    {
        File.WriteAllText(Path.Combine(_root, "lexicon-en-us.txt"), "hello HH AH0 L OW1");
        Piper("vits-piper-en_US-amy-low");

        var model = Assert.Single(VoiceCatalog.Scan(_root));

        Assert.True(model.IsUsable);
        Assert.Equal(VoiceModelKind.Vits, model.Kind);
        Assert.Equal("vits-piper-en_US-amy-low", model.Key);
        Assert.EndsWith("en_US-amy-low.onnx", model.ModelPath);
        Assert.Equal(new[] { Path.Combine(_root, "lexicon-en-us.txt") }, model.Lexicons);
        Assert.Null(model.VoicesPath);
        Assert.Equal(1, model.SpeakerCount);
        Assert.Equal("en-US", model.Culture);

        var voice = Assert.Single(model.Voices());
        Assert.Equal(new SpeechVoice("vits-piper-en_US-amy-low", "en_US-amy-low", "en-US"), voice);
    }

    [Fact]
    public void Scan_OwnLexiconsWinOverShared_AndRulesAreFound()
    {
        File.WriteAllText(Path.Combine(_root, "lexicon-en-us.txt"), "");
        var dir = Piper("vits-zh-aishell3");
        File.WriteAllText(Path.Combine(dir, "lexicon.txt"), "");
        File.WriteAllText(Path.Combine(dir, "number.fst"), "");
        File.WriteAllText(Path.Combine(dir, "date.fst"), "");

        var model = Assert.Single(VoiceCatalog.Scan(_root));

        Assert.Equal(new[] { Path.Combine(dir, "lexicon.txt") }, model.Lexicons);
        Assert.Equal(new[] { Path.Combine(dir, "date.fst"), Path.Combine(dir, "number.fst") }, model.RuleFsts);
    }

    [Fact]
    public void Scan_KokoroModel_CountsSpeakersFromVoicesBin()
    {
        var dir = Folder("kokoro-en-v0_19");
        File.WriteAllText(Path.Combine(dir, "model.onnx"), "");
        File.WriteAllText(Path.Combine(dir, "tokens.txt"), "");
        File.WriteAllText(Path.Combine(dir, "lexicon-us-en.txt"), "");
        using (var voices = File.Create(Path.Combine(dir, "voices.bin")))
            voices.SetLength(VoiceCatalog.KokoroBytesPerSpeaker * 3);

        var model = Assert.Single(VoiceCatalog.Scan(_root));

        Assert.Equal(VoiceModelKind.Kokoro, model.Kind);
        Assert.Equal(Path.Combine(dir, "voices.bin"), model.VoicesPath);
        Assert.Equal(3, model.SpeakerCount);
        Assert.Equal(new[] { "kokoro-en-v0_19#0", "kokoro-en-v0_19#1", "kokoro-en-v0_19#2" }, model.Voices().Select(v => v.Id));
        Assert.Equal("kokoro-en-v0_19 · #2", model.Voices().Last().Name);
    }

    [Fact]
    public void Scan_SpeakerNamesFile_NamesAndCountsSpeakers()
    {
        var dir = Piper("vits-piper-en_US-libritts_r-medium", lexicon: true);
        File.WriteAllLines(Path.Combine(dir, "speakers.txt"), ["# names", "p225", "", " p226 "]);

        var model = Assert.Single(VoiceCatalog.Scan(_root));

        Assert.Equal(2, model.SpeakerCount);
        Assert.Equal(new[] { "en_US-libritts_r-medium · p225", "en_US-libritts_r-medium · p226" }, model.Voices().Select(v => v.Name));
    }

    [Fact]
    public void Scan_ReportsWhyAModelCantBeUsed()
    {
        Piper("a-no-lexicon");
        var noTokens = Folder("b-no-tokens");
        File.WriteAllText(Path.Combine(noTokens, "voice.onnx"), "");
        var noModel = Folder("c-no-model");
        File.WriteAllText(Path.Combine(noModel, "tokens.txt"), "");
        File.WriteAllText(Path.Combine(Folder("d-not-a-model"), "notes.txt"), "");

        var models = VoiceCatalog.Scan(_root);

        Assert.Equal(new[] { "a-no-lexicon", "b-no-tokens", "c-no-model", "d-not-a-model" }, models.Select(m => m.Key));
        Assert.All(models, m => Assert.False(m.IsUsable));
        Assert.Contains("lexicon", models[0].Problem);
        Assert.Contains("tokens.txt", models[1].Problem);
        Assert.Contains(".onnx", models[2].Problem);
        Assert.Contains("no voice model here", models[3].Problem); // shown, so a wrong folder doesn't go unnoticed
        Assert.All(models, m => Assert.Empty(m.Voices()));
    }

    [Fact]
    public void Scan_ModelExtractedOneFolderTooDeep_IsFound()
    {
        // voices/vits-piper-en_US-amy-low/vits-piper-en_US-amy-low/...: what "Extract to <name>" tools produce
        var outer = Folder("vits-piper-en_US-amy-low");
        var inner = Directory.CreateDirectory(Path.Combine(outer, "vits-piper-en_US-amy-low")).FullName;
        File.WriteAllText(Path.Combine(inner, "en_US-amy-low.onnx"), "");
        File.WriteAllText(Path.Combine(inner, "tokens.txt"), "");
        File.WriteAllText(Path.Combine(inner, "lexicon.txt"), "");

        var model = Assert.Single(VoiceCatalog.Scan(_root));

        Assert.True(model.IsUsable);
        Assert.Equal("vits-piper-en_US-amy-low", model.Key);
        Assert.Equal(inner, model.Directory);
        Assert.Equal(Path.Combine(inner, "en_US-amy-low.onnx"), model.ModelPath);
    }

    [Fact]
    public void Scan_OnlyOneExtraLevelIsSearched()
    {
        var deeper = Directory.CreateDirectory(Path.Combine(_root, "a", "b", "c")).FullName;
        File.WriteAllText(Path.Combine(deeper, "m.onnx"), "");
        File.WriteAllText(Path.Combine(deeper, "tokens.txt"), "");

        var model = Assert.Single(VoiceCatalog.Scan(_root));

        Assert.False(model.IsUsable);
    }

    [Fact]
    public void Snapshot_ListsArchivesStillToExtract()
    {
        File.WriteAllText(Path.Combine(_root, "vits-piper-en_US-amy-low.tar.bz2"), "");
        File.WriteAllText(Path.Combine(_root, "lexicon-en-us.txt"), "");

        var snapshot = new VoiceCatalog(_root).GetSnapshot();

        Assert.Equal(new[] { "vits-piper-en_US-amy-low.tar.bz2" }, snapshot.Archives);
        Assert.Empty(snapshot.Models);
    }

    [Theory]
    [InlineData("vits-piper-en_US-amy-low.tar.bz2", true)]
    [InlineData("kokoro-en-v0_19.TAR.BZ2", true)]
    [InlineData("voices.zip", true)]
    [InlineData("model.tar", true)]
    [InlineData("lexicon-en-us.txt", false)]
    [InlineData("model.onnx", false)]
    public void IsArchive(string name, bool expected) => Assert.Equal(expected, VoiceCatalog.IsArchive(name));

    [Fact]
    public void PickModel_PrefersTheQuantizedModel()
    {
        Assert.Equal("/v/model.int8.onnx", VoiceCatalog.PickModel(["/v/model.onnx", "/v/model.int8.onnx"]));
        Assert.Equal("/v/model.onnx", VoiceCatalog.PickModel(["/v/other.onnx", "/v/model.onnx"]));
        Assert.Equal("/v/a.onnx", VoiceCatalog.PickModel(["/v/b.onnx", "/v/a.onnx"]));
        Assert.Null(VoiceCatalog.PickModel([]));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(VoiceCatalog.KokoroBytesPerSpeaker - 1, 1)]
    [InlineData(VoiceCatalog.KokoroBytesPerSpeaker, 1)]
    [InlineData(VoiceCatalog.KokoroBytesPerSpeaker * 11, 11)]
    [InlineData(VoiceCatalog.KokoroBytesPerSpeaker * 11 + 4, 1)]
    public void KokoroSpeakerCount(long bytes, int expected) => Assert.Equal(expected, VoiceCatalog.KokoroSpeakerCount(bytes));

    [Fact]
    public void Snapshot_IsReusedUntilTheRefreshInterval()
    {
        long now = 1_000;
        var catalog = new VoiceCatalog(_root, () => now);

        Assert.False(catalog.GetSnapshot().HasUsableVoices);

        Piper("vits-piper-en_US-amy-low", lexicon: true);
        now += 1_000;
        Assert.False(catalog.GetSnapshot().HasUsableVoices); // cached: no disk access per announcement

        now += (long)VoiceCatalog.RefreshInterval.TotalMilliseconds;
        Assert.True(catalog.GetSnapshot().HasUsableVoices);
    }

    [Fact]
    public void Snapshot_RefreshForcesAScan()
    {
        var catalog = new VoiceCatalog(_root, () => 0);
        Assert.False(catalog.GetSnapshot().HasUsableVoices);

        Piper("vits-piper-en_US-amy-low", lexicon: true);

        Assert.True(catalog.GetSnapshot(refresh: true).HasUsableVoices);
    }

    [Fact]
    public void Snapshot_FindsVoicesAndSpeakers()
    {
        Piper("a-voice", lexicon: true);
        var kokoro = Folder("b-kokoro");
        File.WriteAllText(Path.Combine(kokoro, "model.onnx"), "");
        File.WriteAllText(Path.Combine(kokoro, "tokens.txt"), "");
        File.WriteAllText(Path.Combine(kokoro, "lexicon.txt"), "");
        using (var voices = File.Create(Path.Combine(kokoro, "voices.bin")))
            voices.SetLength(VoiceCatalog.KokoroBytesPerSpeaker * 2);

        var snapshot = new VoiceCatalog(_root).GetSnapshot();

        Assert.Equal(new[] { "a-voice", "b-kokoro#0", "b-kokoro#1" }, snapshot.Voices().Select(v => v.Id));
        Assert.Equal("a-voice", snapshot.Default?.Key);

        Assert.True(snapshot.TryFind("b-kokoro#1", out var model, out var speaker));
        Assert.Equal(("b-kokoro", 1), (model.Key, speaker));

        Assert.False(snapshot.TryFind("b-kokoro#2", out _, out _)); // no such speaker
        Assert.False(snapshot.TryFind("gone", out _, out _));
        Assert.False(snapshot.TryFind(null, out _, out _));
    }

    [Fact]
    public void Snapshot_FolderNamedWithAHash_IsFoundByItsWholeName()
    {
        Piper("voice#2", lexicon: true);

        var snapshot = new VoiceCatalog(_root).GetSnapshot();

        Assert.True(snapshot.TryFind("voice#2", out var model, out var speaker));
        Assert.Equal(("voice#2", 0), (model.Key, speaker));
    }

    // ───────────── Tuning ─────────────

    [Theory]
    [InlineData(0, 1f)]
    [InlineData(10, 2f)]
    [InlineData(-10, 0.5f)]
    [InlineData(99, 2f)]
    public void Speed_UsesTheSharedCurve(int rate, float expected) => Assert.Equal(expected, SpeechTuning.Speed(rate), 4);

    [Theory]
    [InlineData(100, 1f)]
    [InlineData(50, 0.5f)]
    [InlineData(-5, 0f)]
    [InlineData(500, 1f)]
    public void Gain_FollowsVolume(int volume, float expected) => Assert.Equal(expected, SpeechTuning.Gain(volume), 4);

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 1)]
    [InlineData(8, 2)]
    [InlineData(32, 2)]
    public void Threads_LeaveTheCpuToTheGame(int cores, int expected) => Assert.Equal(expected, SpeechTuning.Threads(cores));

    [Fact]
    public void Platforms_MatchTheShippedNativeLibraries()
    {
        Assert.True(SpeechTuning.IsPlatformSupported(OSPlatform.Windows, Architecture.X64));
        Assert.False(SpeechTuning.IsPlatformSupported(OSPlatform.Windows, Architecture.Arm64));
        Assert.False(SpeechTuning.IsPlatformSupported(OSPlatform.Windows, Architecture.X86));
        Assert.True(SpeechTuning.IsPlatformSupported(OSPlatform.Linux, Architecture.X64));
        Assert.True(SpeechTuning.IsPlatformSupported(OSPlatform.Linux, Architecture.Arm64));
        Assert.True(SpeechTuning.IsPlatformSupported(OSPlatform.OSX, Architecture.Arm64));
        Assert.True(SpeechTuning.IsPlatformSupported(OSPlatform.OSX, Architecture.X64));
        Assert.False(SpeechTuning.IsPlatformSupported(OSPlatform.FreeBSD, Architecture.X64));
    }

    // ───────────── sherpa-onnx configuration (managed structs only, nothing native) ─────────────

    [Fact]
    public void Config_Piper_UsesVitsWithItsLexiconAndOneSentenceAtATime()
    {
        var model = Model(VoiceModelKind.Vits, lexicons: ["/v/lexicon-en-us.txt", "/v/extra.txt"], fsts: ["/v/a.fst", "/v/b.fst"]);

        var config = SherpaOnnxSynthesizer.BuildConfig(model, threads: 2);

        Assert.Equal("/v/m.onnx", config.Model.Vits.Model);
        Assert.Equal("/v/tokens.txt", config.Model.Vits.Tokens);
        Assert.Equal("/v/lexicon-en-us.txt,/v/extra.txt", config.Model.Vits.Lexicon);
        Assert.Equal("", config.Model.Kokoro.Model);
        Assert.Equal("/v/a.fst,/v/b.fst", config.RuleFsts);
        Assert.Equal(1, config.MaxNumSentences);
        Assert.Equal(2, config.Model.NumThreads);
        Assert.Equal("cpu", config.Model.Provider);
    }

    [Fact]
    public void Config_Kokoro_UsesItsVoices()
    {
        var model = Model(VoiceModelKind.Kokoro, lexicons: ["/v/lexicon.txt"]);

        var config = SherpaOnnxSynthesizer.BuildConfig(model, threads: 1);

        Assert.Equal("/v/m.onnx", config.Model.Kokoro.Model);
        Assert.Equal("/v/voices.bin", config.Model.Kokoro.Voices);
        Assert.Equal("/v/tokens.txt", config.Model.Kokoro.Tokens);
        Assert.Equal("/v/lexicon.txt", config.Model.Kokoro.Lexicon);
        Assert.Equal("", config.Model.Vits.Model);
    }

    [Fact]
    public void Synthesizer_CanTellAModelThatFailedToLoad()
        => Assert.True(SherpaOnnxSynthesizer.CanDetectFailedLoad, "sherpa-onnx changed OfflineTts: update IsCreated");

    // ───────────── Audio cache ─────────────

    [Fact]
    public void Cache_ReturnsWhatWasStored()
    {
        var cache = new AudioCache(100);
        var key = new AudioCacheKey("v", 0, "Hello");
        var audio = new SpeechAudio([0.1f, 0.2f], 22050);

        Assert.False(cache.TryGet(key, out _));
        cache.Add(key, audio);

        Assert.True(cache.TryGet(key, out var hit));
        Assert.Same(audio, hit);
        Assert.False(cache.TryGet(key with { Rate = 1 }, out _));
        Assert.False(cache.TryGet(key with { VoiceId = "w" }, out _));
    }

    [Fact]
    public void Cache_DropsTheLeastRecentlyUsed_ByTotalSamples()
    {
        var cache = new AudioCache(10);
        var a = new AudioCacheKey("v", 0, "a");
        var b = new AudioCacheKey("v", 0, "b");
        var c = new AudioCacheKey("v", 0, "c");

        cache.Add(a, Audio(4));
        cache.Add(b, Audio(4));
        Assert.True(cache.TryGet(a, out _)); // a is now the most recent
        cache.Add(c, Audio(4));

        Assert.True(cache.TryGet(a, out _));
        Assert.False(cache.TryGet(b, out _));
        Assert.True(cache.TryGet(c, out _));
        Assert.Equal(8, cache.Size);
    }

    [Fact]
    public void Cache_SkipsEmptyAndOversizedAudio_AndReplacesEntries()
    {
        var cache = new AudioCache(10);
        var key = new AudioCacheKey("v", 0, "a");

        cache.Add(key, Audio(0));
        cache.Add(key with { Text = "big" }, Audio(11));
        Assert.Equal(0, cache.Count);

        cache.Add(key, Audio(3));
        cache.Add(key, Audio(5));
        Assert.Equal(1, cache.Count);
        Assert.Equal(5, cache.Size);

        cache.Clear();
        Assert.Equal(0, cache.Size);
    }

    // ───────────── Sample feeder ─────────────

    [Fact]
    public void Feeder_PlaysChunksInOrder_AcrossBuffers()
    {
        var feeder = new SampleFeeder(1f);
        feeder.Add([1, 2, 3]);
        feeder.Add([4, 5]);
        feeder.Complete();

        var first = new float[4];
        Assert.False(feeder.Fill(first));
        Assert.Equal(new[] { 1f, 2f, 3f, 4f }, first);

        var second = new float[4];
        Assert.True(feeder.Fill(second));
        Assert.Equal(new[] { 5f, 0f, 0f, 0f }, second);
    }

    [Fact]
    public void Feeder_PadsWithSilenceUntilGenerationCatchesUp()
    {
        var feeder = new SampleFeeder(1f);
        var buffer = new float[3];
        buffer.AsSpan().Fill(9);

        Assert.False(feeder.Fill(buffer)); // not completed: keep the device open
        Assert.Equal(new[] { 0f, 0f, 0f }, buffer);

        feeder.Add([7]);
        Assert.False(feeder.Fill(buffer));
        Assert.Equal(new[] { 7f, 0f, 0f }, buffer);

        feeder.Complete();
        Assert.True(feeder.Fill(buffer));
    }

    [Fact]
    public void Feeder_AppliesGain()
    {
        var feeder = new SampleFeeder(0.5f);
        feeder.Add([1f, -0.5f]);
        feeder.Complete();

        var buffer = new float[2];
        Assert.True(feeder.Fill(buffer));
        Assert.Equal(new[] { 0.5f, -0.25f }, buffer);
    }

    [Fact]
    public void Feeder_CompletedWithNothing_EndsAtOnce()
    {
        var feeder = new SampleFeeder(1f);
        feeder.Add([]);
        feeder.Complete();

        Assert.True(feeder.Fill(new float[8]));
    }

    // ───────────── Settings tab ─────────────

    [Fact]
    public void Settings_ListsModels_WithWhyTheyCantBeUsed()
    {
        File.WriteAllText(Path.Combine(_root, "lexicon-en-us.txt"), "");
        Piper("vits-piper-en_US-amy-low");
        File.WriteAllText(Path.Combine(Folder("z-broken"), "tokens.txt"), "");

        File.WriteAllText(Path.Combine(_root, "kokoro-en-v0_19.tar.bz2"), "");

        var vm = Settings(_root);
        vm.Show(new VoiceCatalog(_root).GetSnapshot());

        Assert.Equal(_root, vm.VoicesFolder);
        Assert.True(vm.HasModels);
        Assert.StartsWith("1 voice ready", vm.StatusText);
        Assert.Equal(new[]
        {
            new VoiceModelRow("en_US-amy-low", "Piper/VITS · en-US · 1 voice", true),
            new VoiceModelRow("z-broken", "Can't be used: no .onnx model file", false),
            new VoiceModelRow("kokoro-en-v0_19.tar.bz2", "Downloaded archive: extract it into its own folder here, then press Refresh.", false)
        }, vm.Models);
    }

    [Fact]
    public async Task Settings_WithoutUsableVoices_SaysSo_WithTheTimeItLooked()
    {
        var vm = Settings(Path.Combine(_root, "missing"));

        await vm.LoadAsync(CancellationToken.None);

        Assert.False(vm.HasModels);
        Assert.StartsWith("No usable voice model", vm.StatusText);
        Assert.Contains(_checkedAt.ToString("T"), vm.StatusText);
    }

    [Fact]
    public async Task Settings_Refresh_FindsModelsAddedMeanwhile()
    {
        var vm = Settings(_root);
        await vm.LoadAsync(CancellationToken.None);
        Assert.False(vm.HasModels);

        Piper("vits-piper-en_US-amy-low", lexicon: true);
        _checkedAt = _checkedAt.AddMinutes(1);
        await vm.RefreshCommand.ExecuteAsync(null);

        Assert.Single(vm.Models);
        Assert.Contains(_checkedAt.ToString("T"), vm.StatusText);
    }

    [Fact]
    public void Settings_OpenFolder_CreatesAndOpensTheVoicesFolder()
    {
        var root = Path.Combine(_root, "voices");
        var vm = Settings(root);

        vm.OpenFolderCommand.Execute(null);

        Assert.True(Directory.Exists(root));
        Assert.Equal(new[] { root }, _opened);
    }

    [Fact]
    public void Settings_DownloadVoices_OpensTheModelsPage()
    {
        var vm = Settings(_root);

        vm.OpenModelsPageCommand.Execute(null);

        Assert.Equal(new[] { NeuralVoicesSettingsViewModel.ModelsUrl }, _opened);
    }

    [Fact]
    public void Settings_WhenNothingCanBeOpened_SaysSo()
    {
        var vm = new NeuralVoicesSettingsViewModel(new VoiceCatalog(_root),
            _ => throw new InvalidOperationException("no file manager"), () => _checkedAt);

        vm.OpenFolderCommand.Execute(null);
        Assert.Contains("no file manager", vm.StatusText);

        vm.OpenModelsPageCommand.Execute(null);
        Assert.Contains(NeuralVoicesSettingsViewModel.ModelsUrl, vm.StatusText); // the address, to copy by hand
    }

    [Fact]
    public void Settings_KokoroRow_CountsVoices()
    {
        var row = NeuralVoicesSettingsViewModel.ToRow(Model(VoiceModelKind.Kokoro, ["/v/l.txt"]) with { SpeakerCount = 11, Culture = null });

        Assert.Equal(new VoiceModelRow("m", "Kokoro · 11 voices", true), row);
    }

    // ───────────── Opening folders and pages ─────────────

    [Fact]
    public void Launcher_Windows_LetsTheShellOpenIt()
    {
        var info = ShellLauncher.StartInfo(@"C:\voices", OSPlatform.Windows);

        Assert.True(info.UseShellExecute);
        Assert.Equal(@"C:\voices", info.FileName);
    }

    [Theory]
    [InlineData("OSX", "open")]
    [InlineData("LINUX", "xdg-open")]
    public void Launcher_MacAndLinux_PassTheTargetAsOneArgument(string os, string command)
    {
        var info = ShellLauncher.StartInfo("/home/cmdr/voices with spaces", OSPlatform.Create(os));

        Assert.False(info.UseShellExecute);
        Assert.Equal(command, info.FileName);
        Assert.Equal(new[] { "/home/cmdr/voices with spaces" }, info.ArgumentList);
    }

    // ───────────── Helpers ─────────────

    private readonly List<string> _opened = [];
    private DateTime _checkedAt = new(2026, 12, 4, 11, 13, 5);

    private NeuralVoicesSettingsViewModel Settings(string root)
        => new(new VoiceCatalog(root), _opened.Add, () => _checkedAt);

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private string Piper(string name, bool lexicon = false)
    {
        var dir = Folder(name);
        var voice = name.StartsWith("vits-piper-", StringComparison.Ordinal) ? name["vits-piper-".Length..] : name;
        File.WriteAllText(Path.Combine(dir, voice + ".onnx"), "");
        File.WriteAllText(Path.Combine(dir, "tokens.txt"), "");
        if (lexicon)
            File.WriteAllText(Path.Combine(dir, "lexicon.txt"), "");
        return dir;
    }

    internal static VoiceModel Model(VoiceModelKind kind, IReadOnlyList<string> lexicons, IReadOnlyList<string>? fsts = null,
        string key = "m", int speakers = 1)
        => new(key, "/v", kind, "/v/m.onnx", "/v/tokens.txt", kind == VoiceModelKind.Kokoro ? "/v/voices.bin" : null,
            lexicons, fsts ?? [], [], speakers, [], "en-US",
            lexicons.Count == 0 ? "no lexicon" : null);

    private static SpeechAudio Audio(int samples) => new(new float[samples], 22050);

    private sealed class Context(string dataDirectory) : IPluginContext
    {
        public string PluginDirectory => AppContext.BaseDirectory;
        public string DataDirectory { get; } = dataDirectory;
        public string DatabasePath => Path.Combine(DataDirectory, "unused.db");

        public IPluginSettings<T> GetSettings<T>() where T : class, new() => throw new NotSupportedException();
    }
}
