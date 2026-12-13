using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using ED.Assistant.Domain.Carriers;
using ED.Assistant.Domain.Combat;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Exploration;
using ED.Assistant.Domain.Mining;
using ED.Assistant.Domain.Session;
using ED.Assistant.Domain.Ships;
using ED.Assistant.Domain.Types;

namespace ED.Assistant.Application.State;

internal class JournalStateApplier : IJournalStateApplier
{
	private const string BIOLOGICAL_SIGNAL = "$SAA_SignalType_Biological;";
	
	private static readonly HashSet<string> NotRecentEvents = new(StringComparer.OrdinalIgnoreCase)
	{
		CommanderEvent.EventName,
		MaterialsEvent.EventName,
		RankEvent.EventName,
		ShipLockerEvent.EventName,
		BaryCentreEvent.EventName,
		FSSSignalDiscoveredEvent.EventName,
		// Read only to keep material counts current; not shown as recent events
		MaterialCountEvent.CollectedEventName,
		MaterialCountEvent.DiscardedEventName,
		MaterialTradeEvent.EventName,
		EngineerCraftEvent.EventName,
		MaterialsSpentEvent.SynthesisEventName,
		MaterialsSpentEvent.TechnologyBrokerEventName,
		MissionMaterialsEvent.EventName,
		EngineerContributionEvent.EventName,
		ScientificResearchEvent.EventName,
		// Read only for the session counters and warnings
		SellExplorationDataEvent.EventName,
		SellExplorationDataEvent.MultiEventName,
		SaaScanCompleteEvent.EventName,
		DiedEvent.EventName,
		ShutdownEvent.EventName,
		HullDamageEvent.EventName,
		// Ship page: the fitted ship and the stored ones
		LoadoutEvent.EventName,
		StoredShipsEvent.EventName,
		ShipyardEvent.SwapEventName,
		ShipyardEvent.BuyEventName,
		ShipyardEvent.SellEventName,
		ShipyardEvent.TransferEventName,
		ShipyardEvent.SellOnRebuyEventName,
		// Missions page
		MissionsEvent.EventName,
		MissionAcceptedEvent.EventName,
		MissionEndedEvent.CompletedEventName,
		MissionEndedEvent.FailedEventName,
		MissionEndedEvent.AbandonedEventName,
		MissionRedirectedEvent.EventName,
		// Mining page
		ProspectedAsteroidEvent.EventName,
		MiningRefinedEvent.EventName,
		LaunchDroneEvent.EventName,
		AsteroidCrackedEvent.EventName,
		CargoEvent.EventName,
		DronesTradeEvent.BuyEventName,
		DronesTradeEvent.SellEventName,
		EjectCargoEvent.EventName,
		// Safety alerts
		ApproachBodyEvent.EventName,
		InterdictedEvent.EventName,
		// Session earnings
		RedeemVoucherEvent.EventName,
		MarketSellEvent.EventName,
		// Carrier page
		CarrierStatsEvent.EventName,
		CarrierJumpRequestEvent.EventName,
		CarrierUpdateEvent.LocationEventName,
		CarrierUpdateEvent.CancelledEventName,
		CarrierUpdateEvent.FuelEventName,
		CarrierFinance.EventName,
		CarrierBankTransferEvent.EventName,
		// Colonisation page
		DockedEvent.EventName,
		ColonisationConstructionDepotEvent.EventName,
		ColonisationContributionEvent.EventName,
		ColonisationClaimEvent.ClaimEventName,
		ColonisationClaimEvent.ReleaseEventName,
		// Combat page
		BountyEvent.EventName,
		FactionKillBondEvent.EventName,
		// Powerplay page
		PowerplayEvent.StatusEventName,
		PowerplayEvent.MeritsEventName,
		PowerplayEvent.RankEventName,
		PowerplayEvent.JoinEventName,
		PowerplayEvent.LeaveEventName,
		PowerplayEvent.DefectEventName,
		PowerplayEvent.SalaryEventName,
		// Engineers & ranks page (a Promotion is shown)
		EngineerProgressEvent.EventName,
		RankProgressEvent.EventName,
		ReputationEvent.EventName,
		// Suits & weapons page (purchases, sales and upgrades are shown)
		SuitLoadoutEvent.EventName,
		SuitLoadoutEvent.SwitchEventName,
		SuitLoadoutEvent.CreateEventName,
		LoadoutModuleEvent.EquipEventName,
		LoadoutModuleEvent.RemoveEventName
	};

	/// <summary>The limpets' name in the cargo hold.</summary>
	private const string LimpetCargo = "drones";

	/// <summary>The hull warning is said from this health down (0…1).</summary>
	internal const double HullWarningHealth = 0.5;

	/// <summary>Surface gravity (in g) from which an approach is announced: landing gets risky.</summary>
	internal const double HighGravity = 1.5;

	private const double StandardGravity = 9.80665;

	public Task ApplyFromFilesAsync(JournalState state, IEnumerable<string> filePaths,
		CancellationToken cancellationToken = default) => ApplyFromLinesAsync(state,
			ReadLinesFromFilesAsync(filePaths, cancellationToken), cancellationToken);
	
	private static int BioCount(IEnumerable<SignalItem>? signals) =>
		signals?.Where(s => string.Equals(s.TypeId, BIOLOGICAL_SIGNAL, StringComparison.OrdinalIgnoreCase))
			.Sum(s => s.Count) ?? 0;

	public async Task ApplyFromLinesAsync(JournalState state, IAsyncEnumerable<string> lines,
		CancellationToken cancellationToken = default)
	{
		var dispatcher = CreateDispatcher(state);
		await dispatcher.DispatchAsync(CaptureAsync(state.Log, lines, cancellationToken), cancellationToken).ConfigureAwait(false);
	}

	private static readonly Lazy<IReadOnlySet<string>> Subscribed =
		new(() => CreateDispatcher(new JournalState()).EventNames);

	/// <summary>
	/// The events that change the state (case-insensitive). Any other line only shows on the Journal
	/// page: the journal cache keeps just these for files read before.
	/// </summary>
	public static IReadOnlySet<string> SubscribedEvents => Subscribed.Value;

	/// <summary>Every handler of the state, on a new dispatcher bound to <paramref name="state"/>.</summary>
	private static JournalEventDispatcher CreateDispatcher(JournalState state)
	{
		// Used through their interfaces: the applier only depends on the dispatch/aggregate contracts
		var dispatcher = new JournalEventDispatcher();
		var aggregator = new JournalStateAggregator(dispatcher);

		dispatcher.OnAny(e =>
		{
			state.LastEvent = e;

			if (!NotRecentEvents.Contains(e.Event))
				state.AddRecentEvent(e);
		});

		dispatcher.On<ScanOrganicEvent>(ScanOrganicEvent.EventName, e =>
		{
			var previous = PreviousScan(state, e);

			if (e.ScanType == ScanType.Analyse)
			{
				// Third sample: only now is the species collected and worth something when sold
				if (previous?.ScanType != ScanType.Analyse)
				{
					Count(s => s with { SpeciesAnalysed = s.SpeciesAnalysed + 1 });
					state.PendingEvaluatorChanges.Add(new OrganicSampled(
						e.Timestamp, e.SystemAddress, e.BodyId, e.SpeciesId, HasFirstFootStep(state, e)));
					state.PendingAnnouncements.Add(Sample(state, e, 3));
				}
			}
			else if (e.ScanType == ScanType.Sample)
			{
				// The game writes Log, Sample, Sample + Analyse: only the first Sample is the second sample
				if (previous is null || previous.ScanType != ScanType.Sample)
				{
					state.PendingEvaluatorChanges.Add(new OrganicSampleIncomplete(
						e.Timestamp, e.SystemAddress, e.BodyId, e.SpeciesId));
					state.PendingAnnouncements.Add(Sample(state, e, 2));
				}
			}
			else if (e.ScanType == ScanType.Log)
			{
				DropAbandonedSamples(state, e);
				state.PendingAnnouncements.Add(Sample(state, e, 1));
			}

			state.Organics.Add(e);
		});

		dispatcher.On<DisembarkEvent>(DisembarkEvent.EventName, e =>
		{
			if (!e.OnPlanet || e.OnStation)
				return;

			// Once per body: later walks on it (or journals read again) are not first footfalls
			if (!state.Footfalls.Add((e.SystemAddress, e.BodyId)))
				return;

			if (state.Scans.TryGetValue(e.BodyId, out var scan) &&
			    scan.SystemAddress == e.SystemAddress &&
			    !scan.WasFootfalled)
			{
				state.PendingAnnouncements.Add(new FirstFootfallAlert(e.SystemAddress, e.BodyId,
					string.IsNullOrWhiteSpace(e.Body) ? scan.BodyName : e.Body));
			}
		});

		dispatcher.On<SellOrganicDataEvent>(SellOrganicDataEvent.EventName, e =>
		{
			state.PendingEvaluatorChanges.Add(new OrganicDataSold(
				e.Timestamp,
				[..(e.BioData ?? []).Select(b => b.SpeciesId)]));
			var earned = (e.BioData ?? []).Sum(b => b.Value + b.Bonus);
			Count(s => s with { OrganicEarnings = s.OrganicEarnings + earned });
		});

		RegisterSessionEvents(dispatcher, state);

		aggregator.RegisterLast<CommanderEvent>(
			CommanderEvent.EventName,
			e => state.Commander = e);

		aggregator.RegisterLast<LoadGameEvent>(
			LoadGameEvent.EventName,
			e =>
			{
				state.LoadGame = e;
				// The session before ends here (at its last line when the game crashed without a Shutdown)
				if (state.Session is { } previous)
					state.PastSessions = [.. state.PastSessions, previous.End is null ? previous with { End = LastTime(state, previous) } : previous];
				// A login starts a new session
				state.Session = new SessionStats(e.Timestamp);
				state.Missions = state.Missions.ResetCounters();
				state.Mining = state.Mining.Restart();
				state.Combat = state.Combat.ResetKills();
				state.Powerplay = state.Powerplay.ResetSession();
			});

		aggregator.RegisterLast<MaterialsEvent>(
			MaterialsEvent.EventName,
			e =>
			{
				state.Materials = e;
				state.Inventory = MaterialInventory.From(e);
			});

		RegisterMaterialChanges(dispatcher, state);
		RegisterShipEvents(dispatcher, state);
		RegisterMissionEvents(dispatcher, state);
		RegisterMiningEvents(dispatcher, state);
		RegisterSafetyEvents(dispatcher, state);
		RegisterCarrierEvents(dispatcher, state);
		RegisterColonisationEvents(dispatcher, state);
		RegisterCombatEvents(dispatcher, state);
		RegisterPowerplayEvents(dispatcher, state);
		RegisterRankAndEngineerEvents(dispatcher, state);
		RegisterGearEvents(dispatcher, state);

		aggregator.RegisterLast<RankEvent>(
			RankEvent.EventName,
			e =>
			{
				state.Ranks = e;
				state.CommanderRanks = state.CommanderRanks.WithRanks(e);
			});

		aggregator.RegisterLast<ShipLockerEvent>(
			ShipLockerEvent.EventName,
			e =>
			{
				// After login the game writes the contents to ShipLocker.json and the journal line
				// has none: keep what the last full line said rather than an empty locker
				if (e.Items is null && e.Components is null && e.Consumables is null && e.Data is null && state.ShipLocker is not null)
					return;
				state.ShipLocker = e;
			});

		aggregator.RegisterLast<FSDJumpEvent>(
			FSDJumpEvent.EventName,
			e =>
			{
				ClearSystemData(state);

				state.Location = null;
				state.FSDJump = e;
				state.Powerplay = state.Powerplay.WithSystem(e, e.StarSystem);
				Count(s => s with { Jumps = s.Jumps + 1, Distance = s.Distance + e.JumpDist });
			});

		aggregator.RegisterByKey(
			ScanEvent.EventName,
			e =>
			{
				// Each body once per visit to its system; nav beacon data isn't the commander's own scan
				if (!state.Scans.ContainsKey(e.BodyId) && e.ScanType != "NavBeaconDetail")
					Count(s => s with { BodiesScanned = s.BodiesScanned + 1 });

				// Its data is carried until sold: worth something on the Sessions page right away
				state.Exploration = state.Exploration.Scanned(e);

				// The arrival star is scanned on arrival: never discovered means nobody was here before
				if (IsUndiscoveredArrivalStar(state, e))
					state.PendingAnnouncements.Add(new UndiscoveredSystemAlert(e.SystemAddress, e.StarSystem, e.StarType));

				// A planet worth mapping, said on its first scan of the visit
				if (ValuableBody(state, e) is { } valuable)
					state.PendingAnnouncements.Add(valuable);

				return e.BodyId;
			},
			state.Scans);

		aggregator.RegisterByKey(
			FSSBodySignalsEvent.EventName,
			e =>
			{
				var bio = BioCount(e.Signals);
				if (bio > 0)
					state.PendingAlerts.Add(new BioAlert(e.SystemAddress, e.BodyId, e.BodyName, bio, null));
				
				return e.BodyId;
			},
			state.FSSSignals);

		aggregator.RegisterByKey(
			BaryCentreEvent.EventName,
			e => e.BodyId,
			state.BaryCentres);

		aggregator.RegisterByKey(
			SAASignalsFoundEvent.EventName,
			e =>
			{
				var bio = BioCount(e.Signals);
				if (bio > 0)
				{
					var genera = e.Genuses?
						.Select(g => string.IsNullOrWhiteSpace(g.Genus) ? g.GenusId : g.Genus)
						.Distinct()
						.ToArray();

					state.PendingAlerts.Add(new BioAlert(e.SystemAddress, e.BodyId, e.BodyName, bio, genera));
				}
				
				return e.BodyId;
			},
			state.SAASignals);

		aggregator.RegisterByKey<FSSSignalDiscoveredEvent, string>(
			FSSSignalDiscoveredEvent.EventName,
			e => e.Key,
			state.SystemSignals);

		aggregator.RegisterLast<LocationEvent>(
			LocationEvent.EventName,
			ApplyLocation);

		aggregator.RegisterLast<LocationEvent>(
			"CarrierJump",
			ApplyLocation);

		return dispatcher;

		// Session counters only exist after a login
		void Count(Func<SessionStats, SessionStats> change)
		{
			if (state.Session is { } session)
				state.Session = change(session);
		}

		void ApplyLocation(LocationEvent e)
		{
			if (state.CurrentSystemAddress != e.SystemAddress)
			{
				ClearSystemData(state);
				state.FSDJump = null;
			}

			state.Location = e;
			state.Powerplay = state.Powerplay.WithSystem(e, e.StarSystem);
		}
	}
	
	/// <summary>Sales, maps, deaths and the end of the game for the session counters; hull damage for the warning.</summary>
	private static void RegisterSessionEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<SellExplorationDataEvent>(SellExplorationDataEvent.EventName, Sold);
		dispatcher.On<SellExplorationDataEvent>(SellExplorationDataEvent.MultiEventName, Sold);
		dispatcher.On<SaaScanCompleteEvent>(SaaScanCompleteEvent.EventName, e =>
		{
			Count(s => s with { BodiesMapped = s.BodiesMapped + 1 });
			state.Exploration = state.Exploration.Mapped(e.Timestamp, e.SystemAddress, e.BodyId);
			// Kept for the current system only: the overlay shows its bodies as mapped
			if (e.SystemAddress == state.CurrentSystemAddress)
				state.MappedBodies.Add(e.BodyId);
		});
		dispatcher.On<MissionEndedEvent>(MissionEndedEvent.CompletedEventName,
			e => Count(s => s with { MissionEarnings = s.MissionEarnings + Math.Max(0, e.Reward ?? 0) }));
		dispatcher.On<RedeemVoucherEvent>(RedeemVoucherEvent.EventName, e =>
		{
			if (e.IsCombat)
				Count(s => s with { CombatEarnings = s.CombatEarnings + Math.Max(0, e.Amount) });
		});
		dispatcher.On<MarketSellEvent>(MarketSellEvent.EventName,
			e => Count(s => s with { TradeEarnings = s.TradeEarnings + e.Profit }));
		dispatcher.On<DiedEvent>(DiedEvent.EventName, e =>
		{
			// Every unsold sample and all the cartographic data carried are gone
			state.PendingEvaluatorChanges.Add(new OrganicDataLost(e.Timestamp));
			state.Exploration = state.Exploration.Lost();
			Count(s => s with { Deaths = s.Deaths + 1 });
		});
		dispatcher.On<ShutdownEvent>(ShutdownEvent.EventName,
			e => Count(s => s with { End = e.Timestamp }));
		dispatcher.On<HullDamageEvent>(HullDamageEvent.EventName, e =>
		{
			if (e.PlayerPilot && !e.Fighter && e.Health <= HullWarningHealth)
				state.PendingAnnouncements.Add(new HullDamageAlert(state.CurrentSystemAddress ?? 0, e.Health));
		});
		return;

		void Sold(SellExplorationDataEvent e)
		{
			Count(s => s with { ExplorationEarnings = s.ExplorationEarnings + e.TotalEarnings });
			state.Exploration = state.Exploration.Sold(e.SoldSystems());
		}

		void Count(Func<SessionStats, SessionStats> change)
		{
			if (state.Session is { } session)
				state.Session = change(session);
		}
	}

	/// <summary>Every event that changes material counts between two Materials events.</summary>
	private static void RegisterMaterialChanges(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<MaterialCountEvent>(MaterialCountEvent.CollectedEventName,
			e => state.Inventory = state.Inventory.With((e.Name, e.Count)));
		dispatcher.On<MaterialCountEvent>(MaterialCountEvent.DiscardedEventName,
			e => state.Inventory = state.Inventory.With((e.Name, -e.Count)));
		dispatcher.On<MaterialTradeEvent>(MaterialTradeEvent.EventName,
			e => state.Inventory = state.Inventory.With(
				(e.Paid?.Material ?? string.Empty, -(e.Paid?.Quantity ?? 0)),
				(e.Received?.Material ?? string.Empty, e.Received?.Quantity ?? 0)));
		dispatcher.On<EngineerCraftEvent>(EngineerCraftEvent.EventName,
			e => Spend(e.Ingredients));
		dispatcher.On<MaterialsSpentEvent>(MaterialsSpentEvent.SynthesisEventName,
			e => Spend(e.Materials));
		dispatcher.On<MaterialsSpentEvent>(MaterialsSpentEvent.TechnologyBrokerEventName,
			e => Spend(e.Materials));
		dispatcher.On<MissionMaterialsEvent>(MissionMaterialsEvent.EventName,
			e => Change(e.MaterialsReward, 1));
		dispatcher.On<EngineerContributionEvent>(EngineerContributionEvent.EventName, e =>
		{
			if (string.Equals(e.Type, "Materials", StringComparison.OrdinalIgnoreCase) && e.Material is { } material)
				state.Inventory = state.Inventory.With((material, -e.Quantity));
		});
		dispatcher.On<ScientificResearchEvent>(ScientificResearchEvent.EventName,
			e => state.Inventory = state.Inventory.With((e.Name, -e.Count)));
		return;

		void Spend(List<MaterialAmount>? materials) => Change(materials, -1);

		void Change(List<MaterialAmount>? materials, int sign)
		{
			if (materials is not { Count: > 0 })
				return;

			// Unknown names (an Odyssey item, say) only ever drop out: counts never go below zero
			var changes = new (string, int)[materials.Count];
			for (var i = 0; i < materials.Count; i++)
				changes[i] = (materials[i].Name, sign * materials[i].Count);
			state.Inventory = state.Inventory.With(changes);
		}
	}

	/// <summary>The ship flown (Loadout) and the stored ones (StoredShips and the shipyard events after it).</summary>
	private static void RegisterShipEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<LoadoutEvent>(LoadoutEvent.EventName, e => state.Ship = ShipLoadout.From(e));
		dispatcher.On<StoredShipsEvent>(StoredShipsEvent.EventName, e => state.Fleet = ShipFleet.From(e));
		// Swap: the ship taken out leaves the fleet, the one flown until now stays at the shipyard
		dispatcher.On<ShipyardEvent>(ShipyardEvent.SwapEventName,
			e => state.Fleet = state.Fleet.Store(e.StoreShipId, e.StoreOldShip, e.ShipId, state.Ship));
		// Buy: the old ship is kept (StoreOldShip) or sold (SellOldShip, nothing to keep)
		dispatcher.On<ShipyardEvent>(ShipyardEvent.BuyEventName,
			e => state.Fleet = state.Fleet.Store(e.StoreShipId, e.StoreOldShip, null, state.Ship));
		dispatcher.On<ShipyardEvent>(ShipyardEvent.SellEventName, e => state.Fleet = state.Fleet.Remove(e.SellShipId));
		dispatcher.On<ShipyardEvent>(ShipyardEvent.SellOnRebuyEventName, e => state.Fleet = state.Fleet.Remove(e.SellShipId));
		dispatcher.On<ShipyardEvent>(ShipyardEvent.TransferEventName,
			e => state.Fleet = state.Fleet.Transfer(e.ShipId, e.Timestamp, e.TransferTime));
	}

	/// <summary>Accepted, handed in, failed, abandoned, redirected; the login list sets them straight.</summary>
	private static void RegisterMissionEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<MissionsEvent>(MissionsEvent.EventName, e => state.Missions = state.Missions.Reconcile(e));
		dispatcher.On<MissionAcceptedEvent>(MissionAcceptedEvent.EventName, e => state.Missions = state.Missions.Accept(e));
		dispatcher.On<MissionEndedEvent>(MissionEndedEvent.CompletedEventName, e => state.Missions = state.Missions.End(e));
		dispatcher.On<MissionEndedEvent>(MissionEndedEvent.FailedEventName, e => state.Missions = state.Missions.End(e));
		dispatcher.On<MissionEndedEvent>(MissionEndedEvent.AbandonedEventName, e => state.Missions = state.Missions.End(e));
		dispatcher.On<MissionRedirectedEvent>(MissionRedirectedEvent.EventName, e => state.Missions = state.Missions.Redirect(e));
	}

	/// <summary>Prospects (announced when worth it), refined tons, cracked cores and the limpets in the hold.</summary>
	private static void RegisterMiningEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<ProspectedAsteroidEvent>(ProspectedAsteroidEvent.EventName, e =>
		{
			var prospect = Prospect.From(e);
			state.Mining = state.Mining.WithProspect(prospect);
			if (prospect.IsWorthAnnouncing)
				state.PendingAnnouncements.Add(new ProspectAlert(state.CurrentSystemAddress ?? 0, prospect));
		});
		dispatcher.On<MiningRefinedEvent>(MiningRefinedEvent.EventName,
			e => state.Mining = state.Mining.WithRefined(e.Timestamp, MiningMaterials.Display(e.Type, e.TypeLocalised)));
		dispatcher.On<AsteroidCrackedEvent>(AsteroidCrackedEvent.EventName,
			e => state.Mining = state.Mining.WithCracked(e.Timestamp));
		dispatcher.On<LaunchDroneEvent>(LaunchDroneEvent.EventName,
			e => state.Mining = state.Mining.WithLaunch(e.Type));
		dispatcher.On<CargoEvent>(CargoEvent.EventName, e =>
		{
			// Only the ship's hold, and only the lines that list it (login): later lines just give a total
			if (e.Inventory is null || !string.Equals(e.Vessel ?? "Ship", "Ship", StringComparison.OrdinalIgnoreCase))
				return;

			var limpets = 0;
			foreach (var item in e.Inventory)
			{
				if (string.Equals(item.Name, LimpetCargo, StringComparison.OrdinalIgnoreCase))
					limpets += item.Count;
			}
			state.Mining = state.Mining.WithLimpets(limpets);
		});
		dispatcher.On<DronesTradeEvent>(DronesTradeEvent.BuyEventName,
			e => state.Mining = state.Mining.WithLimpetChange(e.Count));
		dispatcher.On<DronesTradeEvent>(DronesTradeEvent.SellEventName,
			e => state.Mining = state.Mining.WithLimpetChange(-e.Count));
		dispatcher.On<EjectCargoEvent>(EjectCargoEvent.EventName, e =>
		{
			if (string.Equals(e.Type, LimpetCargo, StringComparison.OrdinalIgnoreCase))
				state.Mining = state.Mining.WithLimpetChange(-e.Count);
		});
	}

	/// <summary>The pledge (status at login, joins, defections), merits, rank and salary.</summary>
	private static void RegisterPowerplayEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<PowerplayEvent>(PowerplayEvent.StatusEventName, e => state.Powerplay = state.Powerplay.WithStatus(e));
		dispatcher.On<PowerplayEvent>(PowerplayEvent.MeritsEventName, e => state.Powerplay = state.Powerplay.WithMerits(e));
		dispatcher.On<PowerplayEvent>(PowerplayEvent.RankEventName, e => state.Powerplay = state.Powerplay.WithRank(e));
		dispatcher.On<PowerplayEvent>(PowerplayEvent.JoinEventName, e => state.Powerplay = state.Powerplay.WithJoin(e.Power, e.Timestamp));
		dispatcher.On<PowerplayEvent>(PowerplayEvent.DefectEventName, e => state.Powerplay = state.Powerplay.WithJoin(e.ToPower, e.Timestamp));
		dispatcher.On<PowerplayEvent>(PowerplayEvent.LeaveEventName, _ => state.Powerplay = state.Powerplay.WithLeave());
		dispatcher.On<PowerplayEvent>(PowerplayEvent.SalaryEventName, e => state.Powerplay = state.Powerplay.WithSalary(e.Amount ?? 0));
	}

	/// <summary>Suits and weapons: loadouts worn and made, purchases, sales, upgrades and weapons moved between slots.</summary>
	private static void RegisterGearEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<SuitLoadoutEvent>(SuitLoadoutEvent.EventName, e => state.Gear = state.Gear.WithLoadout(e, isWorn: true));
		dispatcher.On<SuitLoadoutEvent>(SuitLoadoutEvent.SwitchEventName, e => state.Gear = state.Gear.WithLoadout(e, isWorn: true));
		dispatcher.On<SuitLoadoutEvent>(SuitLoadoutEvent.CreateEventName, e => state.Gear = state.Gear.WithLoadout(e, isWorn: false));

		foreach (var name in new[]
		         {
			         GearChangeEvent.BuySuitEventName, GearChangeEvent.BuyWeaponEventName, GearChangeEvent.SellSuitEventName,
			         GearChangeEvent.SellWeaponEventName, GearChangeEvent.UpgradeSuitEventName, GearChangeEvent.UpgradeWeaponEventName
		         })
		{
			var eventName = name;
			dispatcher.On<GearChangeEvent>(eventName, e => state.Gear = state.Gear.WithChange(eventName, e));
		}

		dispatcher.On<LoadoutModuleEvent>(LoadoutModuleEvent.EquipEventName,
			e => state.Gear = state.Gear.WithModule(LoadoutModuleEvent.EquipEventName, e));
		dispatcher.On<LoadoutModuleEvent>(LoadoutModuleEvent.RemoveEventName,
			e => state.Gear = state.Gear.WithModule(LoadoutModuleEvent.RemoveEventName, e));
	}

	/// <summary>Rank progress and promotions, superpower reputation, and the engineers met and unlocked.</summary>
	private static void RegisterRankAndEngineerEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<RankProgressEvent>(RankProgressEvent.EventName,
			e => state.CommanderRanks = state.CommanderRanks.WithProgress(e));
		dispatcher.On<ReputationEvent>(ReputationEvent.EventName,
			e => state.CommanderRanks = state.CommanderRanks.WithReputation(e));
		dispatcher.On<PromotionEvent>(PromotionEvent.EventName, e =>
		{
			state.CommanderRanks = state.CommanderRanks.WithPromotion(e);
			// The dashboard shows the last Rank event: a promotion changes it until the next login
			if (state.Ranks is not null && state.CommanderRanks.HasRanks)
				state.Ranks = state.CommanderRanks.ToRankEvent(e.Timestamp);
		});
		dispatcher.On<EngineerProgressEvent>(EngineerProgressEvent.EventName, e =>
		{
			if (e.Engineers is { } all)
				state.Engineers = state.Engineers.WithAll(all);
			else if (e.Single is { } one)
				state.Engineers = state.Engineers.With(one);
		});
	}

	/// <summary>Vouchers earned (with the system they were earned in), cashed in, or lost with the ship.</summary>
	private static void RegisterCombatEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<BountyEvent>(BountyEvent.EventName,
			e => state.Combat = state.Combat.WithBounty(e, CurrentSystemName(state)));
		dispatcher.On<FactionKillBondEvent>(FactionKillBondEvent.EventName,
			e => state.Combat = state.Combat.WithBond(e, CurrentSystemName(state)));
		dispatcher.On<RedeemVoucherEvent>(RedeemVoucherEvent.EventName,
			e => state.Combat = state.Combat.WithRedeemed(e));
		dispatcher.On<DiedEvent>(DiedEvent.EventName, _ => state.Combat = state.Combat.WithDeath());
	}

	private static string? CurrentSystemName(JournalState state) => state.Location?.StarSystem ?? state.FSDJump?.StarSystem;

	/// <summary>Construction sites (depot, deliveries, named by the station docked at) and claimed systems.</summary>
	private static void RegisterColonisationEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<DockedEvent>(DockedEvent.EventName, e => state.Colonisation = state.Colonisation.WithDocked(e));
		dispatcher.On<ColonisationConstructionDepotEvent>(ColonisationConstructionDepotEvent.EventName,
			e => state.Colonisation = state.Colonisation.WithDepot(e));
		dispatcher.On<ColonisationContributionEvent>(ColonisationContributionEvent.EventName,
			e => state.Colonisation = state.Colonisation.WithContribution(e));
		dispatcher.On<ColonisationClaimEvent>(ColonisationClaimEvent.ClaimEventName,
			e => state.Colonisation = state.Colonisation.WithClaim(e));
		dispatcher.On<ColonisationClaimEvent>(ColonisationClaimEvent.ReleaseEventName,
			e => state.Colonisation = state.Colonisation.WithRelease(e));
	}

	/// <summary>
	/// The commander's own fleet carrier (squadron carriers write the same events and are left out):
	/// its stats, jumps, location, tritium and bank.
	/// </summary>
	private static void RegisterCarrierEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<CarrierStatsEvent>(CarrierStatsEvent.EventName, e =>
		{
			if (FleetCarrier.IsOwn(e.CarrierType))
				state.Carrier = FleetCarrier.From(e, state.Carrier).Settle(e.Timestamp);
		});
		dispatcher.On<CarrierJumpRequestEvent>(CarrierJumpRequestEvent.EventName, e =>
		{
			if (FleetCarrier.IsOwn(e.CarrierType))
				state.Carrier = Own(e.CarrierId).WithJump(e);
		});
		dispatcher.On<CarrierUpdateEvent>(CarrierUpdateEvent.LocationEventName, e =>
		{
			if (FleetCarrier.IsOwn(e.CarrierType))
				state.Carrier = Own(e.CarrierId).WithLocation(e);
		});
		// The rest name the carrier by id only: they change the carrier already known, or nothing
		dispatcher.On<CarrierUpdateEvent>(CarrierUpdateEvent.CancelledEventName, e =>
		{
			if (Known(e.CarrierId) is { } carrier)
				state.Carrier = carrier.WithJumpCancelled(e.Timestamp);
		});
		dispatcher.On<CarrierUpdateEvent>(CarrierUpdateEvent.FuelEventName, e =>
		{
			if (Known(e.CarrierId) is { } carrier && e.Total is { } total)
				state.Carrier = carrier.WithFuel(total);
		});
		dispatcher.On<CarrierFinance>(CarrierFinance.EventName, e =>
		{
			if (Known(e.CarrierId) is { } carrier)
				state.Carrier = carrier.WithFinance(e);
		});
		dispatcher.On<CarrierBankTransferEvent>(CarrierBankTransferEvent.EventName, e =>
		{
			if (Known(e.CarrierId) is { } carrier)
				state.Carrier = carrier.WithBalance(e.CarrierBalance);
		});
		return;

		// A request or location of a carrier not seen yet (no CarrierStats in the journals read) starts it
		FleetCarrier Own(long id) => state.Carrier is { } carrier && carrier.Id == id ? carrier : new FleetCarrier { Id = id };

		FleetCarrier? Known(long id) => state.Carrier is { } carrier && carrier.Id == id ? carrier : null;
	}

	/// <summary>A player interdiction (who did it), and the approach to a high-gravity body.</summary>
	private static void RegisterSafetyEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<InterdictedEvent>(InterdictedEvent.EventName, e =>
		{
			// NPC interdictions are routine; another commander may well be back
			if (!e.IsPlayer)
				return;

			var name = !string.IsNullOrWhiteSpace(e.InterdictorLocalised) ? e.InterdictorLocalised : e.Interdictor;
			state.PendingAnnouncements.Add(new PlayerInterdictionAlert(state.CurrentSystemAddress ?? 0,
				string.IsNullOrWhiteSpace(name) ? "a commander" : name.Trim(), e.Submitted));
		});

		dispatcher.On<ApproachBodyEvent>(ApproachBodyEvent.EventName, e =>
		{
			// Only bodies scanned this visit: the gravity is in their scan
			if (!state.Scans.TryGetValue(e.BodyId, out var scan) || scan.SystemAddress != e.SystemAddress)
				return;

			var gravity = scan.SurfaceGravity / StandardGravity;
			if (gravity >= HighGravity)
			{
				state.PendingAnnouncements.Add(new HighGravityAlert(e.SystemAddress, e.BodyId,
					string.IsNullOrWhiteSpace(e.Body) ? scan.BodyName : e.Body, gravity));
			}
		});
	}

	/// <summary>
	/// A planet worth mapping (a kind explorers look for, or worth <see cref="BodyValues.NotableValue"/>
	/// mapped), on its first scan of the visit; nav beacon data, scanned in bulk, isn't announced.
	/// </summary>
	private static BodyValueAlert? ValuableBody(JournalState state, ScanEvent e)
	{
		if (string.IsNullOrWhiteSpace(e.PlanetClass) || e.ScanType == "NavBeaconDetail" ||
		    (state.Scans.TryGetValue(e.BodyId, out var known) && known.SystemAddress == e.SystemAddress))
			return null;

		var terraformable = BodyValues.IsTerraformable(e.TerraformState);
		var value = BodyValues.Planet(e.PlanetClass, terraformable, e.MassEM,
			firstDiscoverer: !e.WasDiscovered, mapped: true, firstMapped: !e.WasMapped);
		if (!BodyValues.IsNotableKind(e.PlanetClass, terraformable) && value < BodyValues.NotableValue)
			return null;

		return new BodyValueAlert(e.SystemAddress, e.BodyId, e.BodyName,
			BodyValues.KindName(e.PlanetClass, terraformable), value, !e.WasDiscovered, e.WasMapped);
	}

	private static async IAsyncEnumerable<string> CaptureAsync(JournalLog log, IAsyncEnumerable<string> lines,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		await foreach (var line in lines.WithCancellation(cancellationToken).ConfigureAwait(false))
		{
			if (string.IsNullOrWhiteSpace(line))
				continue;

			log.Append(line);
			yield return line;
		}
	}

	/// <summary>When a session without a Shutdown ended: its last journal line (never before its login).</summary>
	private static DateTime LastTime(JournalState state, SessionStats session) =>
		state.LastEvent is { } last && last.Timestamp > session.Start ? last.Timestamp : session.Start;

	private static void ClearSystemData(JournalState state)
	{
		state.Scans.Clear();
		state.FSSSignals.Clear();
		state.BaryCentres.Clear();
		state.Organics.Clear();
		state.SAASignals.Clear();
		state.SystemSignals.Clear();
		state.MappedBodies.Clear();
	}
	
	// The last scan of the same species on the same body, before this one
	private static ScanOrganicEvent? PreviousScan(JournalState state, ScanOrganicEvent e) =>
		state.Organics.LastOrDefault(o =>
			o.SystemAddress == e.SystemAddress &&
			o.BodyId == e.BodyId &&
			string.Equals(o.SpeciesId, e.SpeciesId, StringComparison.OrdinalIgnoreCase));

	/// <summary>
	/// The genetic sampler holds one species: logging another one before the third sample discards
	/// the samples taken so far (the game writes no event for it). Their scans are removed, so the
	/// species goes back to "Not collected" with no progress. Only the latest scan can belong to an
	/// unfinished species; its scans since its last Analyse are at the end of the list.
	/// </summary>
	internal static void DropAbandonedSamples(JournalState state, ScanOrganicEvent e)
	{
		var organics = state.Organics;
		if (organics.Count == 0)
			return;

		var last = organics[^1];
		if (last.ScanType == ScanType.Analyse || SameSpecies(last, e))
			return;

		var i = organics.Count - 1;
		while (i >= 0 && SameSpecies(organics[i], last) && organics[i].ScanType != ScanType.Analyse)
			i--;

		organics.RemoveRange(i + 1, organics.Count - 1 - i);
	}

	private static bool SameSpecies(ScanOrganicEvent a, ScanOrganicEvent b) =>
		a.SystemAddress == b.SystemAddress &&
		a.BodyId == b.BodyId &&
		string.Equals(a.SpeciesId, b.SpeciesId, StringComparison.OrdinalIgnoreCase);

	private static SampleAlert Sample(JournalState state, ScanOrganicEvent e, int samples) => new(
		e.SystemAddress,
		e.BodyId,
		SpeciesName(e),
		samples,
		e.SpeciesId,
		state.Scans.TryGetValue(e.BodyId, out var scan) && scan.SystemAddress == e.SystemAddress ? scan.BodyName : string.Empty,
		HasFirstFootStep(state, e));

	private static bool IsUndiscoveredArrivalStar(JournalState state, ScanEvent e) =>
		!string.IsNullOrEmpty(e.StarType) &&
		e.DistanceFromArrivalLS == 0 &&
		!e.WasDiscovered &&
		// Scanned again in the same visit: said once
		!(state.Scans.TryGetValue(e.BodyId, out var known) && known.SystemAddress == e.SystemAddress);

	private static string SpeciesName(ScanOrganicEvent e) =>
		!string.IsNullOrWhiteSpace(e.Species) ? e.Species
		: !string.IsNullOrWhiteSpace(e.Genus) ? e.Genus
		: "Unknown species";

	private static bool HasFirstFootStep(JournalState state, ScanOrganicEvent e) =>
		state.Scans.TryGetValue(e.BodyId, out var scan) &&
		scan.SystemAddress == e.SystemAddress &&
		!scan.WasFootfalled;

	/// <summary>Journal files read in large blocks: the reader buffers, the file stream doesn't buffer again.</summary>
	internal const int ReadBufferSize = 64 * 1024;

	private static async IAsyncEnumerable<string> ReadLinesFromFilesAsync(IEnumerable<string> filePaths,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		foreach (var filePath in filePaths)
		{
			await foreach (var line in ReadFileLinesAsync(filePath, cancellationToken).ConfigureAwait(false))
				yield return line;
		}
	}

	/// <summary>One journal file's lines, as the state reads them.</summary>
	internal static async IAsyncEnumerable<string> ReadFileLinesAsync(string filePath,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		// Synchronous handle: the load runs on a pool thread, and one 64 KB read per block costs
		// less than an overlapped read per 4 KB. Read-only and sharing everything (write, delete,
		// rename), like the watcher: the game must never find its journal held by us
		await using var stream = new FileStream(filePath, new FileStreamOptions
		{
			Mode = FileMode.Open,
			Access = FileAccess.Read,
			Share = FileShare.ReadWrite | FileShare.Delete,
			Options = FileOptions.SequentialScan,
			BufferSize = 0
		});

		using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, ReadBufferSize);

		while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
			yield return line;
	}
}