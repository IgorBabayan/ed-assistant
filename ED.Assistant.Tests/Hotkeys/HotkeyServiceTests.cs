using ED.Assistant.Application.Hotkeys;
using ED.Assistant.Domain.Hotkeys;

namespace ED.Assistant.Tests.Hotkeys;

/// <summary>Hotkeys from Settings: registered with the OS only when set, and their actions run.</summary>
public sealed class HotkeyServiceTests
{
    private sealed class FakeHotkeys(string? limitation = null) : IGlobalHotkeys
    {
        public Dictionary<int, HotkeyGesture> Registered { get; } = new();
        public HashSet<string> Taken { get; } = [];
        public int Unregisters { get; private set; }
        public bool Disposed { get; private set; }
        public string? Limitation { get; } = limitation;
        public event Action<int>? Pressed;

        public Task<bool> RegisterAsync(int id, HotkeyGesture gesture)
        {
            if (Taken.Contains(gesture.ToString()))
                return Task.FromResult(false);
            Registered[id] = gesture;
            return Task.FromResult(true);
        }

        public Task UnregisterAllAsync()
        {
            Unregisters++;
            Registered.Clear();
            return Task.CompletedTask;
        }

        public void Press(HotkeyAction action) => Pressed?.Invoke((int)action);

        public void Dispose() => Disposed = true;
    }

    private sealed class RecordingActions : IHotkeyActions
    {
        public List<HotkeyAction> Ran { get; } = [];
        public void Run(HotkeyAction action) => Ran.Add(action);
    }

    private readonly FakeHotkeys _os = new();
    private readonly RecordingActions _actions = new();
    private int _created;

    private HotkeyService Service(Dictionary<string, string>? saved = null) =>
        new(() => { _created++; return _os; }, _actions, () => saved ?? new Dictionary<string, string>());

    [Fact]
    public async Task NoneSet_StartsNothing()
    {
        using var service = Service();
        await service.StartAsync();

        Assert.Equal(0, _created);
        Assert.All(service.Statuses, s => Assert.False(s.IsActive));
        Assert.Equal(HotkeyGesture.Actions, service.Statuses.Select(s => s.Action));
    }

    [Fact]
    public async Task SetHotkeys_AreRegistered_AndRunTheirActions()
    {
        using var service = Service(new() { ["ToggleOverlay"] = "Ctrl+Shift+O", ["StopSpeech"] = "F9" });
        await service.StartAsync();

        Assert.Equal(1, _created);
        Assert.Equal("Ctrl+Shift+O", _os.Registered[(int)HotkeyAction.ToggleOverlay].ToString());
        Assert.Equal("F9", _os.Registered[(int)HotkeyAction.StopSpeech].ToString());
        Assert.True(service.Statuses[0].IsActive);
        Assert.Null(service.Statuses[0].Problem);
        Assert.False(service.Statuses[1].IsActive);

        _os.Press(HotkeyAction.ToggleOverlay);
        _os.Press(HotkeyAction.StopSpeech);
        Assert.Equal(new[] { HotkeyAction.ToggleOverlay, HotkeyAction.StopSpeech }, _actions.Ran);
    }

    [Fact]
    public async Task NewSettings_ReplaceTheHotkeys_AndTheSameOnesChangeNothing()
    {
        using var service = Service(new() { ["ToggleOverlay"] = "Ctrl+Shift+O" });
        await service.StartAsync();

        await service.ApplyAsync(new Dictionary<string, string> { ["ToggleOverlay"] = "ctrl+shift+o" });
        Assert.Equal(1, _os.Unregisters);

        await service.ApplyAsync(new Dictionary<string, string> { ["ShowMainWindow"] = "Alt+F1" });
        Assert.Equal(2, _os.Unregisters);
        Assert.Equal(new[] { (int)HotkeyAction.ShowMainWindow }, _os.Registered.Keys);

        // All cleared: the registrations go, the OS hook object stays for the next ones
        await service.ApplyAsync(new Dictionary<string, string>());
        Assert.Empty(_os.Registered);
        Assert.Equal(1, _created);
    }

    [Fact]
    public async Task Problems_AreReported()
    {
        _os.Taken.Add("Ctrl+Shift+O");
        using var service = Service(new()
        {
            ["ToggleOverlay"] = "Ctrl+Shift+O",
            ["ShowMainWindow"] = "Ctrl+Alt+M",
            ["StopSpeech"] = "Ctrl+Alt+M"
        });
        await service.StartAsync();

        Assert.Contains("taken by another app", service.Statuses[0].Problem);
        Assert.True(service.Statuses[1].IsActive);
        Assert.Contains("Also set for", service.Statuses[2].Problem);
    }

    [Fact]
    public async Task UnreadableSaved_IsReported()
    {
        using var service = Service(new() { ["ToggleOverlay"] = "Shift+O" });
        await service.StartAsync();

        Assert.Equal(0, _created);
        Assert.Contains("isn't a hotkey", service.Statuses[0].Problem);
    }

    [Fact]
    public async Task UnsupportedSystem_SaysWhy()
    {
        using var service = new HotkeyService(() => new UnsupportedGlobalHotkeys("Not here."), _actions,
            () => new Dictionary<string, string> { ["ToggleOverlay"] = "F9" });
        await service.StartAsync();

        Assert.Equal("Not here.", service.Statuses[0].Problem);
        Assert.Equal("Not here.", service.Limitation);
    }

    [Fact]
    public async Task UnknownIds_AndFailingActions_AreIgnored()
    {
        using var service = Service(new() { ["ToggleOverlay"] = "F9" });
        await service.StartAsync();

        _os.Press((HotkeyAction)42);
        Assert.Empty(_actions.Ran);
    }

    [Fact]
    public async Task Dispose_ReleasesTheOsHooks()
    {
        var service = Service(new() { ["ToggleOverlay"] = "F9" });
        await service.StartAsync();

        service.Dispose();

        Assert.True(_os.Disposed);
    }
}
