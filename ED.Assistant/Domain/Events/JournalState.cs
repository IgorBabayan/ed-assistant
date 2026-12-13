using ED.Assistant.Domain.Carriers;
using ED.Assistant.Domain.Colonisation;
using ED.Assistant.Domain.Combat;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.Mining;
using ED.Assistant.Domain.Powerplay;
using ED.Assistant.Domain.Odyssey;
using ED.Assistant.Domain.Ranks;
using ED.Assistant.Domain.Missions;
using ED.Assistant.Domain.Session;
using ED.Assistant.Domain.Ships;
using ED.Assistant.Domain.Types;

namespace ED.Assistant.Domain.Events;

public sealed class JournalState
{
    public const int RecentEventsCapacity = 50;

    private readonly List<IJournalEvent> _recentEvents = [];

    public string? FileName { get; set; }
    public IJournalEvent? LastEvent { get; set; }

    public CommanderEvent? Commander { get; set; }
    public LoadGameEvent? LoadGame { get; set; }
    public MaterialsEvent? Materials { get; set; }

    /// <summary>
    /// Material counts: the last Materials event plus every change since (collected, traded,
    /// crafted...). Immutable, shared by snapshots.
    /// </summary>
    public MaterialInventory Inventory { get; set; } = MaterialInventory.Unknown;

    /// <summary>Counters since the last game login; null before one. Immutable, shared by snapshots.</summary>
    public SessionStats? Session { get; set; }

    /// <summary>
    /// The sessions before <see cref="Session"/> in the journals read, oldest first, each ended.
    /// Replaced (never changed) when one ends, so snapshots share it.
    /// </summary>
    public IReadOnlyList<SessionStats> PastSessions { get; set; } = [];

    /// <summary>Cartographic data scanned or mapped and not sold yet. Immutable, shared by snapshots.</summary>
    public ExplorationLedger Exploration { get; set; } = ExplorationLedger.Empty;
    public RankEvent? Ranks { get; set; }
    public FSDJumpEvent? FSDJump { get; set; }
    public ShipLockerEvent? ShipLocker { get; set; }

    /// <summary>The ship flown, from the last Loadout; null before one. Immutable, shared by snapshots.</summary>
    public ShipLoadout? Ship { get; set; }

    /// <summary>The stored ships. Immutable, shared by snapshots.</summary>
    public ShipFleet Fleet { get; set; } = ShipFleet.Empty;

    /// <summary>Active missions and the ones handed in this session. Immutable, shared by snapshots.</summary>
    public MissionLog Missions { get; set; } = MissionLog.Empty;

    /// <summary>Prospects, refined tons and limpets since the last login. Immutable, shared by snapshots.</summary>
    public MiningStats Mining { get; set; } = MiningStats.Empty;

    /// <summary>The commander's fleet carrier; null before one is seen. Immutable, shared by snapshots.</summary>
    public FleetCarrier? Carrier { get; set; }

    /// <summary>Construction sites and claimed systems. Immutable, shared by snapshots.</summary>
    public ColonisationLog Colonisation { get; set; } = ColonisationLog.Empty;

    /// <summary>Unclaimed bounties and combat bonds, and the kills this session. Immutable, shared by snapshots.</summary>
    public CombatLedger Combat { get; set; } = CombatLedger.Empty;

    /// <summary>The pledge, merits and the current system's Powerplay state. Immutable, shared by snapshots.</summary>
    public PowerplayStatus Powerplay { get; set; } = PowerplayStatus.Empty;

    /// <summary>Ranks with the way to the next one, and superpower reputation. Immutable, shared by snapshots.</summary>
    public CommanderRanks CommanderRanks { get; set; } = CommanderRanks.Empty;

    /// <summary>The engineers met, unlocked and their grades. Immutable, shared by snapshots.</summary>
    public EngineerRoster Engineers { get; set; } = EngineerRoster.Empty;

    /// <summary>Suits and weapons seen in the journals, and the loadout worn. Immutable, shared by snapshots.</summary>
    public OdysseyGear Gear { get; set; } = OdysseyGear.Empty;

    public List<ScanOrganicEvent> Organics { get; } = [];
    public List<EvaluatorChange> PendingEvaluatorChanges { get; } = [];
    
    public List<BioAlert> PendingAlerts { get; } = [];
    public List<Announcement> PendingAnnouncements { get; } = [];

    /// <summary>Bodies the commander has disembarked on: a first footfall is announced only once.</summary>
    public HashSet<(long SystemAddress, int BodyId)> Footfalls { get; } = [];

    public Dictionary<int, ScanEvent> Scans { get; } = new();
    public Dictionary<int, SAASignalsFoundEvent> SAASignals { get; } = new();
    public Dictionary<int, BaryCentreEvent> BaryCentres { get; } = new();
    public Dictionary<int, FSSBodySignalsEvent> FSSSignals { get; } = new();

    /// <summary>Bodies of the current system the commander mapped with probes (SAAScanComplete) this visit.</summary>
    public HashSet<int> MappedBodies { get; } = [];

    /// <summary>System-level signals (USS, stations, carriers...) keyed by <see cref="FSSSignalDiscoveredEvent.Key"/>.</summary>
    public Dictionary<string, FSSSignalDiscoveredEvent> SystemSignals { get; } = new();

    /// <summary>Latest journal events, oldest first. Survives system changes.</summary>
    public IReadOnlyList<IJournalEvent> RecentEvents => _recentEvents;
    
    public JournalLog Log { get; private init; } = new();

    public LocationEvent? Location { get; set; }

    public long? CurrentSystemAddress =>
        Location?.SystemAddress ?? FSDJump?.SystemAddress;

    public void AddRecentEvent(IJournalEvent journalEvent)
    {
        _recentEvents.Add(journalEvent);

        if (_recentEvents.Count > RecentEventsCapacity)
            _recentEvents.RemoveRange(0, _recentEvents.Count - RecentEventsCapacity);
    }

    public JournalState CreateSnapshot()
    {
        var copy = new JournalState
        {
            FileName = FileName, LastEvent = LastEvent, Commander = Commander,
            LoadGame = LoadGame, Materials = Materials, Inventory = Inventory, Session = Session, PastSessions = PastSessions,
            Exploration = Exploration,
            Ranks = Ranks, FSDJump = FSDJump,
            ShipLocker = ShipLocker, Location = Location, Log = Log,
            Ship = Ship, Fleet = Fleet, Missions = Missions, Mining = Mining, Carrier = Carrier,
            Colonisation = Colonisation, Combat = Combat, Powerplay = Powerplay,
            CommanderRanks = CommanderRanks, Engineers = Engineers, Gear = Gear
        };
        copy.Organics.AddRange(Organics);
        copy.Footfalls.UnionWith(Footfalls);
        copy.MappedBodies.UnionWith(MappedBodies);
        copy.PendingEvaluatorChanges.AddRange(PendingEvaluatorChanges);
        copy._recentEvents.AddRange(_recentEvents);
        foreach (var pair in Scans) copy.Scans.Add(pair.Key, pair.Value);
        foreach (var pair in SAASignals) copy.SAASignals.Add(pair.Key, pair.Value);
        foreach (var pair in BaryCentres) copy.BaryCentres.Add(pair.Key, pair.Value);
        foreach (var pair in FSSSignals) copy.FSSSignals.Add(pair.Key, pair.Value);
        foreach (var pair in SystemSignals) copy.SystemSignals.Add(pair.Key, pair.Value);
        return copy;
    }
}