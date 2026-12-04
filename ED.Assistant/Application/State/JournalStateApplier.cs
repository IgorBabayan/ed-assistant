using System.IO;
using System.Runtime.CompilerServices;
using ED.Assistant.Domain.Engineering;
using ED.Assistant.Domain.Session;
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
		HullDamageEvent.EventName
	};

	/// <summary>The hull warning is said from this health down (0…1).</summary>
	internal const double HullWarningHealth = 0.5;

	public Task ApplyFromFilesAsync(JournalState state, IEnumerable<string> filePaths,
		CancellationToken cancellationToken = default) => ApplyFromLinesAsync(state,
			ReadLinesFromFilesAsync(filePaths, cancellationToken), cancellationToken);
	
	private static int BioCount(IEnumerable<SignalItem>? signals) =>
		signals?.Where(s => string.Equals(s.TypeId, BIOLOGICAL_SIGNAL, StringComparison.OrdinalIgnoreCase))
			.Sum(s => s.Count) ?? 0;

	public async Task ApplyFromLinesAsync(JournalState state, IAsyncEnumerable<string> lines,
		CancellationToken cancellationToken = default)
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
				// A login starts a new session
				state.Session = new SessionStats(e.Timestamp);
			});

		aggregator.RegisterLast<MaterialsEvent>(
			MaterialsEvent.EventName,
			e =>
			{
				state.Materials = e;
				state.Inventory = MaterialInventory.From(e);
			});

		RegisterMaterialChanges(dispatcher, state);

		aggregator.RegisterLast<RankEvent>(
			RankEvent.EventName,
			e => state.Ranks = e);

		aggregator.RegisterLast<ShipLockerEvent>(
			ShipLockerEvent.EventName,
			e => state.ShipLocker = e);

		aggregator.RegisterLast<FSDJumpEvent>(
			FSDJumpEvent.EventName,
			e =>
			{
				ClearSystemData(state);

				state.Location = null;
				state.FSDJump = e;
				Count(s => s with { Jumps = s.Jumps + 1, Distance = s.Distance + e.JumpDist });
			});

		aggregator.RegisterByKey(
			ScanEvent.EventName,
			e =>
			{
				// Each body once per visit to its system; nav beacon data isn't the commander's own scan
				if (!state.Scans.ContainsKey(e.BodyId) && e.ScanType != "NavBeaconDetail")
					Count(s => s with { BodiesScanned = s.BodiesScanned + 1 });

				// The arrival star is scanned on arrival: never discovered means nobody was here before
				if (IsUndiscoveredArrivalStar(state, e))
					state.PendingAnnouncements.Add(new UndiscoveredSystemAlert(e.SystemAddress, e.StarSystem, e.StarType));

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

		await dispatcher.DispatchAsync(CaptureAsync(state.Log, lines, cancellationToken), cancellationToken);
		return;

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
		}
	}
	
	/// <summary>Sales, maps, deaths and the end of the game for the session counters; hull damage for the warning.</summary>
	private static void RegisterSessionEvents(IJournalEventDispatcher dispatcher, JournalState state)
	{
		dispatcher.On<SellExplorationDataEvent>(SellExplorationDataEvent.EventName, Sold);
		dispatcher.On<SellExplorationDataEvent>(SellExplorationDataEvent.MultiEventName, Sold);
		dispatcher.On<SaaScanCompleteEvent>(SaaScanCompleteEvent.EventName,
			_ => Count(s => s with { BodiesMapped = s.BodiesMapped + 1 }));
		dispatcher.On<DiedEvent>(DiedEvent.EventName, e =>
		{
			// Every unsold sample is gone
			state.PendingEvaluatorChanges.Add(new OrganicDataLost(e.Timestamp));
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

		void Sold(SellExplorationDataEvent e) =>
			Count(s => s with { ExplorationEarnings = s.ExplorationEarnings + e.TotalEarnings });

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

	private static async IAsyncEnumerable<string> CaptureAsync(JournalLog log, IAsyncEnumerable<string> lines,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		await foreach (var line in lines.WithCancellation(cancellationToken))
		{
			if (string.IsNullOrWhiteSpace(line))
				continue;

			log.Append(line);
			yield return line;
		}
	}

	private static void ClearSystemData(JournalState state)
	{
		state.Scans.Clear();
		state.FSSSignals.Clear();
		state.BaryCentres.Clear();
		state.Organics.Clear();
		state.SAASignals.Clear();
		state.SystemSignals.Clear();
	}
	
	// The last scan of the same species on the same body, before this one
	private static ScanOrganicEvent? PreviousScan(JournalState state, ScanOrganicEvent e) =>
		state.Organics.LastOrDefault(o =>
			o.SystemAddress == e.SystemAddress &&
			o.BodyId == e.BodyId &&
			string.Equals(o.SpeciesId, e.SpeciesId, StringComparison.OrdinalIgnoreCase));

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

	private static async IAsyncEnumerable<string> ReadLinesFromFilesAsync(IEnumerable<string> filePaths,
		[EnumeratorCancellation] CancellationToken cancellationToken = default)
	{
		foreach (var filePath in filePaths)
		{
			await using var stream = new FileStream(filePath, new FileStreamOptions
			{
				Mode = FileMode.Open,
				Access = FileAccess.Read,
				Share = FileShare.ReadWrite,
				Options = FileOptions.Asynchronous | FileOptions.SequentialScan
			});

			using var reader = new StreamReader(stream);

			while (await reader.ReadLineAsync(cancellationToken) is { } line)
				yield return line;
		}
	}
}