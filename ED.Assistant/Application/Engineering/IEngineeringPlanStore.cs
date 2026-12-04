using ED.Assistant.Domain.Engineering;

namespace ED.Assistant.Application.Engineering;

/// <summary>The engineering shopping list, kept between runs.</summary>
public interface IEngineeringPlanStore
{
	IReadOnlyList<EngineeringGoal> Load();

	/// <summary>Replaces the saved list; written in the background.</summary>
	void Save(IReadOnlyList<EngineeringGoal> goals);
}
