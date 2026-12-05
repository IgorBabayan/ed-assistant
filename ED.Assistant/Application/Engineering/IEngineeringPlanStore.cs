using ED.Assistant.Domain.Engineering;

namespace ED.Assistant.Application.Engineering;

/// <summary>The engineering shopping list, kept between runs.</summary>
public interface IEngineeringPlanStore
{
	IReadOnlyList<EngineeringGoal> Load();

	/// <summary>Replaces the saved list; written in the background.</summary>
	void Save(IReadOnlyList<EngineeringGoal> goals);

	/// <summary>The list was replaced (raised on the thread that saved it). A store that never changes needn't raise it.</summary>
	event EventHandler? Changed
	{
		add { }
		remove { }
	}
}
