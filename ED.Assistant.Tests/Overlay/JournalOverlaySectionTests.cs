using ED.Assistant.Application.State;
using ED.Assistant.Domain.Events;
using ED.Assistant.Plugins;
using ED.Assistant.Presentation.Helpers.Overlay;
using ED.Assistant.Tests.Mining;

namespace ED.Assistant.Tests.Overlay;

/// <summary>The app's own overlay blocks: listen only while the overlay does, change only when their text does.</summary>
public sealed class JournalOverlaySectionTests
{
    private sealed class CountingStore : IJournalStateStore
    {
        private EventHandler<JournalState>? _changed;
        public JournalState CurrentState { get; private set; } = new();
        public int Listeners => _changed?.GetInvocationList().Length ?? 0;

        public event EventHandler<JournalState>? StateChanged
        {
            add => _changed += value;
            remove => _changed -= value;
        }

        public void Update(JournalState state)
        {
            CurrentState = state;
            _changed?.Invoke(this, state);
        }
    }

    private sealed class CountingSection(IJournalStateStore store) : JournalOverlaySection(store)
    {
        public int Builds { get; private set; }
        protected override object? SourceOf(JournalState state) => state.Mining;

        protected override PluginOverlayContent? Build(JournalState state, DateTime utcNow)
        {
            Builds++;
            return state.Mining.HasActivity ? new PluginOverlayContent("T", state.Mining.Prospected.ToString(), []) : null;
        }
    }

    private readonly CountingStore _store = new();

    private static JournalState WithProspects(int count)
    {
        var state = new JournalState();
        for (var i = 0; i < count; i++)
            state.Mining = state.Mining.WithProspect(MiningStatsTests.Read(MiningStatsTests.Platinum));
        return state;
    }

    [Fact]
    public void ListensToTheStore_OnlyWhileListenedTo()
    {
        using var section = new CountingSection(_store);
        EventHandler handler = (_, _) => { };

        Assert.Equal(0, _store.Listeners);
        section.Changed += handler;
        Assert.Equal(1, _store.Listeners);
        section.Changed -= handler;
        Assert.Equal(0, _store.Listeners);
    }

    [Fact]
    public void Current_IsBuiltFromTheStore_WhenNobodyListens()
    {
        using var section = new CountingSection(_store);
        _store.Update(WithProspects(2));

        Assert.Equal("2", section.Current?.Headline);
    }

    [Fact]
    public void Changed_OnlyWhenTheTextChanges()
    {
        using var section = new CountingSection(_store);
        var raised = 0;
        section.Changed += (_, _) => raised++;
        Assert.Null(section.Current);

        var state = WithProspects(1);
        _store.Update(state);
        Assert.Equal(1, raised);

        // Same mining stats: not even rebuilt
        var builds = section.Builds;
        var snapshot = state.CreateSnapshot();
        _store.Update(snapshot);
        Assert.Equal(builds, section.Builds);

        // New stats, same text: rebuilt, but nothing raised
        snapshot.Mining = snapshot.Mining with { Cracked = 1 };
        _store.Update(snapshot);
        Assert.Equal(1, raised);

        _store.Update(WithProspects(2));
        Assert.Equal(2, raised);
        Assert.Equal("2", section.Current?.Headline);
    }

    [Fact]
    public void Clock_RebuildsTheTimes()
    {
        using var section = new CountingSection(_store);
        _ = section.Current;
        var builds = section.Builds;

        section.OnClock();

        Assert.Equal(builds + 1, section.Builds);
    }

    [Fact]
    public void MissionsAndMining_ReadTheirOwnState()
    {
        var state = WithProspects(1);
        _store.Update(state);

        using var mining = new MiningOverlaySection(_store);
        using var missions = new MissionsOverlaySection(_store);

        Assert.Equal("MINING", mining.Current?.Title);
        Assert.Null(missions.Current);
    }
}
