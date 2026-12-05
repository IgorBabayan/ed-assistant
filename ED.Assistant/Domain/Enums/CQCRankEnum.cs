using System.ComponentModel.DataAnnotations;

namespace ED.Assistant.Domain.Enums;

/// <summary>CQC (Arena) ranks, as the journal's Rank event numbers them.</summary>
public enum CQCRankEnum
{
	[Display(Name = "Helpless")] Helpless = 0,
	[Display(Name = "Mostly Helpless")] MostlyHelpless,
	[Display(Name = "Amateur")] Amateur,
	[Display(Name = "Semi Professional")] SemiProfessional,
	[Display(Name = "Professional")] Professional,
	[Display(Name = "Champion")] Champion,
	[Display(Name = "Hero")] Hero,
	[Display(Name = "Legend")] Legend,
	[Display(Name = "Elite")] Elite,
	[Display(Name = "Elite I")] Elite1,
	[Display(Name = "Elite II")] Elite2,
	[Display(Name = "Elite III")] Elite3,
	[Display(Name = "Elite IV")] Elite4,
	[Display(Name = "Elite V")] Elite5
}
