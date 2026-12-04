using System.Text.Json.Nodes;
using ED.Assistant.Plugins.MarketConnector.Edsm;

namespace ED.Assistant.Tests.MarketConnector;

/// <summary>The game state EDSM's journal API needs, added to every event as transient fields.</summary>
public sealed class EdsmJournalTests
{
    private const string At = "2026-12-04T14:00:00Z";

    internal static string Fileheader(string version = "4.2.0.100", string build = "r1 ") =>
        $$"""{"timestamp":"{{At}}","event":"Fileheader","part":1,"gameversion":"{{version}}","build":"{{build}}"}""";

    internal static string LoadGame(string commander = "Jameson", long shipId = 7) =>
        $$"""{"timestamp":"{{At}}","event":"LoadGame","Commander":"{{commander}}","ShipID":{{shipId}},"gameversion":"4.2.0.100","build":"r1 "}""";

    internal static string FsdJump(string system = "Sol", long address = 10477373803, string at = At) =>
        $$"""{"timestamp":"{{at}}","event":"FSDJump","StarSystem":"{{system}}","SystemAddress":{{address}},"StarPos":[0.0,0.0,0.0],"JumpDist":8.5}""";

    internal static string Docked(string station = "Abraham Lincoln", long marketId = 128016640, string at = At) =>
        $$"""{"timestamp":"{{at}}","event":"Docked","StationName":"{{station}}","StarSystem":"Sol","SystemAddress":10477373803,"MarketID":{{marketId}}}""";

    internal static string Event(string name, string at = At) => $$"""{"timestamp":"{{at}}","event":"{{name}}"}""";

    private static EdsmEvent? Apply(EdsmJournal journal, string line, bool wanted = true) =>
        journal.Apply((string)JsonNode.Parse(line)!["event"]!, line, wanted);

    private static EdsmJournal Playing(params string[] lines)
    {
        var journal = new EdsmJournal();
        foreach (var line in new[] { Fileheader(), LoadGame() }.Concat(lines))
            Apply(journal, line);
        return journal;
    }

    [Fact]
    public void Event_CarriesTheSessionAndTransientState()
    {
        var journal = Playing(FsdJump(), Docked());

        var e = Apply(journal, Event("MarketBuy"))!;

        Assert.Equal("Jameson", e.Commander);
        Assert.Equal("4.2.0.100", e.GameVersion);
        Assert.Equal("r1 ", e.GameBuild);
        Assert.Equal("MarketBuy", e.EventName);
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 14, 0, 0, TimeSpan.Zero), e.Timestamp);
        Assert.Equal(10477373803, (long?)e.Message["_systemAddress"]);
        Assert.Equal("Sol", (string?)e.Message["_systemName"]);
        Assert.Equal("[0.0,0.0,0.0]", e.Message["_systemCoordinates"]!.ToJsonString());   // as the journal wrote it
        Assert.Equal(128016640, (long?)e.Message["_marketId"]);
        Assert.Equal("Abraham Lincoln", (string?)e.Message["_stationName"]);
        Assert.Equal(7, (long?)e.Message["_shipId"]);
        Assert.Equal("MarketBuy", (string?)e.Message["event"]);   // the line itself is kept
    }

    [Fact]
    public void Jump_CarriesTheNewSystem_AndUndockingForgetsTheStation()
    {
        var journal = Playing(FsdJump(), Docked(), Event("Undocked"));

        var jump = Apply(journal, FsdJump("Alpha Centauri", 3932277478106))!;

        Assert.Equal("Alpha Centauri", (string?)jump.Message["_systemName"]);
        Assert.Equal(3932277478106, (long?)jump.Message["_systemAddress"]);
        Assert.Null(jump.Message["_marketId"]);
        Assert.Null(jump.Message["_stationName"]);
    }

    [Fact]
    public void ShipChanges_FollowTheShipId()
    {
        var journal = Playing();
        Apply(journal, """{"timestamp":"2026-12-04T14:00:00Z","event":"ShipyardSwap","ShipType":"anaconda","ShipID":12}""");
        Assert.Equal(12, (long?)Apply(journal, Event("MarketBuy"))!.Message["_shipId"]);

        Apply(journal, """{"timestamp":"2026-12-04T14:00:00Z","event":"ShipyardBuy","ShipType":"sidewinder"}""");
        Assert.Null(Apply(journal, Event("MarketBuy"))!.Message["_shipId"]);
    }

    [Fact]
    public void DiscardedEvents_AreNeverSent_UntilEdsmsListSaysOtherwise()
    {
        var journal = Playing(FsdJump());

        Assert.Null(Apply(journal, Event("Music")));
        Assert.Null(Apply(journal, Event("Shutdown")));
        Assert.NotNull(Apply(journal, Event("MarketBuy")));

        journal.SetDiscarded(new HashSet<string> { "MarketBuy" });
        Assert.Null(Apply(journal, Event("MarketBuy")));
        Assert.NotNull(Apply(journal, Event("Music")));

        journal.SetDiscarded(null);   // a failed read keeps the list
        Assert.True(journal.IsDiscarded("MarketBuy"));
    }

    [Fact]
    public void NotWanted_FollowsTheStateButSendsNothing()
    {
        var journal = new EdsmJournal();
        Assert.Null(Apply(journal, Fileheader(), wanted: false));
        Assert.Null(Apply(journal, LoadGame(), wanted: false));
        Assert.Null(Apply(journal, FsdJump(), wanted: false));

        Assert.Equal("Sol", (string?)Apply(journal, Event("MarketBuy"))!.Message["_systemName"]);
    }

    [Theory]
    [InlineData("3.8.0.407")]          // Legacy
    [InlineData("4.0.0.1450 beta")]    // beta
    [InlineData("")]                   // unknown
    public void OnlyTheLiveGameIsSent(string version)
    {
        var journal = new EdsmJournal();
        Apply(journal, Fileheader(version));
        Apply(journal, $$"""{"timestamp":"{{At}}","event":"Commander","Name":"Jameson"}""");

        Assert.False(journal.IsLiveGame);
        Assert.Null(Apply(journal, Event("MarketBuy")));
    }

    [Fact]
    public void BeforeTheCommanderIsKnown_NothingIsSent()
    {
        var journal = new EdsmJournal();
        Apply(journal, Fileheader());

        Assert.Null(Apply(journal, Event("MarketBuy")));
    }

    [Fact]
    public void NewGameSession_ForgetsThePreviousOne()
    {
        var journal = Playing(FsdJump(), Docked());
        Apply(journal, Fileheader());

        Assert.Null(journal.Commander);
        Apply(journal, LoadGame("Other"));
        var e = Apply(journal, Event("MarketBuy"))!;
        Assert.Equal("Other", e.Commander);
        Assert.Null(e.Message["_systemName"]);
    }

    [Fact]
    public void CrewInAnotherCommandersShip_SendsNothing_UntilQuitting()
    {
        var journal = Playing(FsdJump());

        Apply(journal, $$"""{"timestamp":"{{At}}","event":"JoinACrew","Captain":"Someone"}""");
        Assert.Null(Apply(journal, Event("MarketBuy")));

        Apply(journal, $$"""{"timestamp":"{{At}}","event":"QuitACrew","Captain":"Someone"}""");
        var e = Apply(journal, Event("MarketBuy"))!;
        Assert.Null(e.Message["_systemName"]);   // position unknown until the next arrival
    }

    [Fact]
    public void TrainingSystems_ClearThePosition()
    {
        var journal = Playing(FsdJump());
        Apply(journal, """{"timestamp":"2026-12-04T14:00:00Z","event":"Location","StarSystem":"ProvingGround"}""");

        Assert.Null(Apply(journal, Event("MarketBuy"))!.Message["_systemName"]);
    }

    [Fact]
    public void BrokenLines_AreIgnored()
    {
        var journal = Playing();
        Assert.Null(journal.Apply("MarketBuy", "not json", true));
        Assert.Null(journal.Apply("MarketBuy", """{"event":"MarketBuy"}""", true));   // no timestamp
        Assert.Null(journal.Apply("MarketBuy", "[1]", true));
    }

    [Theory]
    [InlineData("FSDJump", true)]
    [InlineData("Location", true)]
    [InlineData("CarrierJump", true)]
    [InlineData("Docked", true)]
    [InlineData("MarketBuy", false)]
    public void Arrivals_AreSentAtOnce(string eventName, bool trigger) =>
        Assert.Equal(trigger, EdsmJournal.IsTrigger(eventName));
}
