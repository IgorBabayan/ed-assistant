using System.ComponentModel.DataAnnotations;

namespace ED.Assistant.Domain.Enums;

/// <summary>Trade ranks as the journal numbers them: 8 is Elite, 9 to 13 Elite I to V.</summary>
public enum TradeRankEnum
{
	[Display(Name = "Penniless")] Penniless = 0,
	[Display(Name = "Mostly Penniless")] MostlyPenniless,
	[Display(Name = "Peddler")] Peddler,
	[Display(Name = "Dealer")] Dealer,
	[Display(Name = "Merchant")] Merchant,
	[Display(Name = "Broker")] Broker,
	[Display(Name = "Entrepreneur")] Entrepreneur,
	[Display(Name = "Tycoon")] Tycoon,
	[Display(Name = "Elite")] Elite,
	[Display(Name = "Elite I")] EliteI,
	[Display(Name = "Elite II")] EliteII,
	[Display(Name = "Elite III")] EliteIII,
	[Display(Name = "Elite IV")] EliteIV,
	[Display(Name = "Elite V")] EliteV
}
