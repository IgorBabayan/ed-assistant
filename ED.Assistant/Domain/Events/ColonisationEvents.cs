namespace ED.Assistant.Domain.Events;

/// <summary>
/// A construction site's depot: written when docked at it (and refreshed while there). Its
/// progress and every commodity it needs, with how much was already delivered.
/// </summary>
public sealed class ColonisationConstructionDepotEvent : BaseJournalEvent
{
	internal const string EventName = "ColonisationConstructionDepot";

	[JsonPropertyName("MarketID")]
	public long MarketId { get; set; }

	/// <summary>0…1.</summary>
	[JsonPropertyName("ConstructionProgress")]
	public double ConstructionProgress { get; set; }

	[JsonPropertyName("ConstructionComplete")]
	public bool ConstructionComplete { get; set; }

	[JsonPropertyName("ConstructionFailed")]
	public bool ConstructionFailed { get; set; }

	[JsonPropertyName("ResourcesRequired")]
	public List<ColonisationResource>? ResourcesRequired { get; set; }
}

public sealed class ColonisationResource
{
	/// <summary>"$aluminium_name;".</summary>
	[JsonPropertyName("Name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("Name_Localised")]
	public string? NameLocalised { get; set; }

	[JsonPropertyName("RequiredAmount")]
	public int RequiredAmount { get; set; }

	[JsonPropertyName("ProvidedAmount")]
	public int ProvidedAmount { get; set; }

	/// <summary>Credits paid per ton delivered.</summary>
	[JsonPropertyName("Payment")]
	public long Payment { get; set; }
}

/// <summary>Commodities the commander delivered to a construction depot.</summary>
public sealed class ColonisationContributionEvent : BaseJournalEvent
{
	internal const string EventName = "ColonisationContribution";

	[JsonPropertyName("MarketID")]
	public long MarketId { get; set; }

	[JsonPropertyName("Contributions")]
	public List<ColonisationDelivery>? Contributions { get; set; }
}

public sealed class ColonisationDelivery
{
	[JsonPropertyName("Name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("Name_Localised")]
	public string? NameLocalised { get; set; }

	[JsonPropertyName("Amount")]
	public int Amount { get; set; }
}

/// <summary>A system claimed for colonisation (ColonisationSystemClaim), or the claim given up (…Release).</summary>
public sealed class ColonisationClaimEvent : BaseJournalEvent
{
	internal const string ClaimEventName = "ColonisationSystemClaim";
	internal const string ReleaseEventName = "ColonisationSystemClaimRelease";

	[JsonPropertyName("StarSystem")]
	public string? StarSystem { get; set; }

	[JsonPropertyName("SystemAddress")]
	public long SystemAddress { get; set; }
}

/// <summary>Docked at a station: names the construction depot whose MarketID it shares.</summary>
public sealed class DockedEvent : BaseJournalEvent
{
	internal const string EventName = "Docked";

	[JsonPropertyName("StationName")]
	public string? StationName { get; set; }

	[JsonPropertyName("StationName_Localised")]
	public string? StationNameLocalised { get; set; }

	[JsonPropertyName("StarSystem")]
	public string? StarSystem { get; set; }

	[JsonPropertyName("MarketID")]
	public long MarketId { get; set; }
}
