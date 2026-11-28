using ED.Assistant.Domain.Events;

namespace ED.Assistant.Tests.Domain;

public class JournalStateTests
{
    [Fact]
    public void CurrentSystemAddress_PrefersLocationOverFsdJump()
    {
        var state = new JournalState();
        Assert.Null(state.CurrentSystemAddress);

        state.FSDJump = new FSDJumpEvent { SystemAddress = 1 };
        Assert.Equal(1L, state.CurrentSystemAddress);

        state.Location = new LocationEvent { SystemAddress = 2 };
        Assert.Equal(2L, state.CurrentSystemAddress);
    }

    [Fact]
    public void AddRecentEvent_KeepsOnlyTheNewestEvents()
    {
        var state = new JournalState();
        var total = JournalState.RecentEventsCapacity + 10;

        for (var i = 0; i < total; i++)
            state.AddRecentEvent(new ScanEvent { BodyId = i });

        Assert.Equal(JournalState.RecentEventsCapacity, state.RecentEvents.Count);
        Assert.Equal(10, ((ScanEvent)state.RecentEvents[0]).BodyId);
        Assert.Equal(total - 1, ((ScanEvent)state.RecentEvents[^1]).BodyId);
    }

    [Fact]
    public void CreateSnapshot_CopiesCollections_AndIsIndependent()
    {
        var state = new JournalState
        {
            FileName = "Journal.log",
            Location = new LocationEvent { SystemAddress = 5, StarSystem = "Sol" }
        };
        state.Scans[1] = new ScanEvent { BodyId = 1 };
        state.FSSSignals[1] = new FSSBodySignalsEvent { BodyId = 1 };
        state.SAASignals[1] = new SAASignalsFoundEvent { BodyId = 1 };
        state.BaryCentres[2] = new BaryCentreEvent();
        state.SystemSignals["k"] = new FSSSignalDiscoveredEvent();
        state.Organics.Add(new ScanOrganicEvent());
        state.AddRecentEvent(new LocationEvent());

        var snapshot = state.CreateSnapshot();

        Assert.Equal("Journal.log", snapshot.FileName);
        Assert.Same(state.Location, snapshot.Location);
        Assert.Same(state.Log, snapshot.Log);
        Assert.Single(snapshot.Scans);
        Assert.Single(snapshot.FSSSignals);
        Assert.Single(snapshot.SAASignals);
        Assert.Single(snapshot.BaryCentres);
        Assert.Single(snapshot.SystemSignals);
        Assert.Single(snapshot.Organics);
        Assert.Single(snapshot.RecentEvents);

        state.Scans.Clear();
        state.Organics.Clear();
        state.AddRecentEvent(new LocationEvent());

        Assert.Single(snapshot.Scans);
        Assert.Single(snapshot.Organics);
        Assert.Single(snapshot.RecentEvents);
    }
}
